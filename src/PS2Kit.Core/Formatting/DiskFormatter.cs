using System.Security.Cryptography;
using PS2Kit.Core.Capacity;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

public enum FormatStage { Checking, Locking, Partitioning, Formatting, Folders, Verifying, Done }

/// <param name="Percent">0 to 100, for the whole run.</param>
public sealed record FormatProgress(FormatStage Stage, double Percent, string Text);

/// <summary>
/// The formatting sequence: check, lock, check again, replace the table, format, create folders, verify. It decides the
/// order and what to tell the user; <see cref="IDiskOps"/> does the writing. See docs/formatacao.md.
/// </summary>
public sealed class DiskFormatter
{
    private const string PcSafe = "O seu PC não foi afetado.";
    private const string Intact = "Nada foi apagado: o pendrive continua como estava. " + PcSafe;
    private const string Gone = "O que havia no pendrive deve ser considerado apagado, e ele precisa ser formatado de novo. " + PcSafe;
    private const string FormatAgain =
        "Desconecte o pendrive, conecte de novo, atualize a lista e formate outra vez. Se repetir, tente outra porta USB ou outro pendrive.";

    private static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(500);
    private const int MaxWaits = 40;

    private readonly IDiskCatalog _catalog;
    private readonly IDiskOps _ops;
    private readonly ProtectedPaths _paths;
    private readonly DiskLog _log;
    private readonly bool _allowVirtual;
    private readonly Action<TimeSpan> _pause;
    private readonly Func<IDisposable> _keepAwake;

    public DiskFormatter(IDiskCatalog catalog, IDiskOps ops, ProtectedPaths paths, DiskLog log)
        : this(catalog, ops, paths, log, allowVirtual: false) { }

    /// <summary><paramref name="allowVirtual"/> exists only for tests that format a VHD they created.</summary>
    internal DiskFormatter(
        IDiskCatalog catalog, IDiskOps ops, ProtectedPaths paths, DiskLog log, bool allowVirtual, Action<TimeSpan>? pause = null,
        Func<IDisposable>? keepAwake = null)
    {
        _keepAwake = keepAwake ?? KeepAwake.Start;
        _catalog = catalog;
        _ops = ops;
        _paths = paths;
        _log = log;
        _allowVirtual = allowVirtual;
        _pause = pause ?? Thread.Sleep;
    }

    /// <summary>
    /// Formats the disk and returns what Windows read back from it, with the layout already compared with the plan;
    /// <c>Root</c> is the new volume (<c>G:\</c>). Cancelling only works until the table is replaced.
    /// </summary>
    /// <exception cref="DiskFormatException">Anything went wrong; <see cref="DiskFailure.Safe"/> says what was touched.</exception>
    /// <exception cref="OperationCanceledException">Cancelled in time: nothing was erased.</exception>
    public DiskReadBack Run(DiskIdentity expected, ProfileId profile, IProgress<FormatProgress>? progress, CancellationToken ct)
    {
        var run = new RunState(this, expected, profile, progress);
        using var awake = _keepAwake();
        try
        {
            return Run(run, ct);
        }
        catch (OperationCanceledException) when (!run.Touched && ct.IsCancellationRequested)
        {
            run.Log("cancelado antes de apagar");
            throw;
        }
        catch (Exception e)
        {
            var known = e as DiskFormatException;
            var failure = known?.Failure ?? Explain(run, e);
            run.Log($"falhou: {failure.What} {failure.Safe} [{failure.Details}]");
            if (known is not null) throw;
            throw new DiskFormatException(failure, e);
        }
    }

    private DiskReadBack Run(RunState run, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        run.Report(0, "Conferindo o pendrive");
        var disk = Find(run.Expected, _catalog.List()) ?? throw Swapped(Intact, "O disco não está mais na lista, ou mudou.");
        run.Disk = disk;
        run.Log("Conferindo o pendrive");
        if (DiskPolicy.WhyNot(disk, _paths, _allowVirtual) is { } refusal)
            throw Fail(refusal, Intact, "Resolva o que está descrito acima, atualize a lista e tente de novo.", "DiskPolicy");
        var plan = Plan(disk, run.Profile);

        var formatFrom = plan.UseOwnFat32 ? 80 : 10;

        run.Enter(FormatStage.Locking, 3, "Reservando o pendrive");
        using (_ops.LockVolumes(disk))
        {
            // The locked volumes cannot be read now, so only facts that do not depend on them are compared.
            if (Find(run.Expected, _catalog.List()) is not { } again
                || again.BusType != disk.BusType || again.IsSystem is not false || again.IsBoot is not false || again.IsReadOnly is not false)
                throw Swapped(Intact, "O disco mudou entre a primeira e a segunda conferência.");
            ct.ThrowIfCancellationRequested();

            // Our own FAT32 is written in this step, before the table; Windows formats in the next one.
            var writing = plan.UseOwnFat32 ? "Apagando e gravando o FAT32" : "Gravando a nova tabela de partições";
            run.Enter(FormatStage.Partitioning, 6, writing);
            run.Log("vai apagar");
            run.Touched = true;
            try
            {
                _ops.WriteSingleMbrPartition(disk, plan, new StepPercent(run, 6, formatFrom, writing));
            }
            catch (DiskUntouchedException)
            {
                run.Touched = false;
                throw;
            }
        }

        // From here on the old contents are gone: stopping halfway would only leave a useless drive, so no cancelling.
        RequireSameDisk(run.Expected);
        var formatting = plan.UseOwnFat32 ? "Esperando o Windows abrir o pendrive" : "Formatando";
        run.Enter(FormatStage.Formatting, formatFrom, formatting);
        string root;
        try
        {
            root = _ops.FormatVolume(disk, plan, new StepPercent(run, formatFrom, 85, formatting), CancellationToken.None);
        }
        finally
        {
            if (_ops.FormatForced is { } forced) run.Log("Format do Windows com Force: " + (forced ? "sim" : "não"));
        }

        RequireSameDisk(run.Expected);
        run.Enter(FormatStage.Folders, 88, "Criando as pastas");
        foreach (var folder in plan.Profile.Folders) Directory.CreateDirectory(Path.Combine(root, folder));

        run.Enter(FormatStage.Verifying, 92, "Conferindo o resultado");
        var read = _ops.ReadBack(disk.Number);
        Verify(read.Layout, plan, root);
        TryTestFile(root);

        run.Enter(FormatStage.Done, 100, "Pronto");
        run.Log($"pronto em {root}");
        return read;
    }

    private static FormatPlan Plan(DiskInfo disk, ProfileId id)
    {
        var profile = FormatProfile.All.SingleOrDefault(p => p.Id == id)
            ?? throw Fail("O objetivo escolhido não existe nesta versão do PS2 Kit.", Intact, "Escolha um objetivo da lista.", $"ProfileId {(int)id}");
        try
        {
            var plan = FormatPlan.Create(disk, profile);
            // The same arithmetic the writer will do later: a refusal must come while the drive is intact.
            plan.EarlyFat32(disk.LogicalSectorSize);
            return plan;
        }
        catch (NotSupportedException e)
        {
            // These two only throw text written for the user.
            throw Fail(e.Message, Intact, "Escolha outro pendrive ou outro objetivo.", Technical(e));
        }
    }

    /// <summary>The one disk with exactly this identity; null when it is missing, different or repeated.</summary>
    private static DiskInfo? Find(DiskIdentity expected, IReadOnlyList<DiskInfo> disks)
    {
        var same = disks.Where(d => d.Number == expected.Number).ToList();
        return same.Count == 1 && same[0].Identity == expected ? same[0] : null;
    }

    /// <summary>
    /// After the table was replaced: same disk, whatever its new <c>LayoutId</c>. Windows may take a while to list it
    /// again, so absence is waited for; a different disk is refused at once.
    /// </summary>
    private void RequireSameDisk(DiskIdentity expected)
    {
        var wanted = expected with { LayoutId = null };
        for (var waits = 0; ; waits++)
        {
            List<DiskInfo> found;
            IOException? error = null;
            try
            {
                found = _catalog.List().Where(d => d.Number == expected.Number && !d.PartitionsUnread).ToList();
            }
            catch (IOException e)
            {
                found = [];
                error = e;
            }
            if (found.Count == 1 && found[0].Identity with { LayoutId = null } == wanted) return;
            if (found.Count > 0) throw Swapped(Gone, "Outro disco apareceu no lugar depois da nova tabela.");
            if (waits == MaxWaits)
                throw Swapped(Gone, "O disco não voltou para a lista depois da nova tabela." + (error is null ? "" : " " + Technical(error)));
            _pause(Wait);
        }
    }

    private static void Verify(ActualLayout a, FormatPlan p, string root)
    {
        Check("tabela de partições", "MBR", a.IsMbr ? "MBR" : "outra");
        Check("quantidade de partições", 1, a.PartitionCount);
        Check("tipo da partição", p.Profile.MbrType, a.MbrType);
        Check("partição ativa", false, a.IsActive);
        Check("início da partição", p.OffsetBytes, a.OffsetBytes);
        Check("sistema de arquivos", p.Profile.FileSystem, a.FileSystem);
        Check("tamanho do cluster", p.ClusterBytes, a.ClusterBytes);
        Check("nome do pendrive", p.Profile.Label, a.Label);
        Check("letra da unidade", root.ToUpperInvariant(), a.Root.ToUpperInvariant());

        static void Check<T>(string field, T expected, T found)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, found))
                throw Fail($"O pendrive foi formatado, mas a conferência não bateu em: {field}.", Gone, FormatAgain,
                    $"{field}: esperado {expected}, encontrado {found}");
        }
    }

    private static void TryTestFile(string root)
    {
        var path = Path.Combine(root, $"ps2kit-teste-{Guid.NewGuid():N}.tmp");
        var data = RandomNumberGenerator.GetBytes(1 << 20);
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 0))
            {
                file.Write(data);
                file.Flush(flushToDisk: true);
            }
            var back = new byte[data.Length];
            using (var file = new UncachedReadStream(path)) file.ReadExactly(back);
            if (!back.AsSpan().SequenceEqual(data))
                throw Fail("O pendrive foi formatado, mas o arquivo de teste voltou diferente do que foi gravado.", Gone,
                    "Use outro pendrive: este pode estar com defeito.", "O arquivo de teste de 1 MiB não é igual ao gravado.");
        }
        catch
        {
            // The first error is the one that matters.
            try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        File.Delete(path);
    }

    private static DiskFailure Explain(RunState run, Exception e)
    {
        var details = $"{run.Stage}: {Technical(e)}";
        var programs = e is VolumeInUseException { Programs: { Count: > 0 } names } ? string.Join(", ", names) : null;
        if (run.Touched && e is DiskChangedException)
            return new(
                "Não consegui confirmar o que gravei no pendrive. Ele pode ter sido trocado ou desconectado durante a formatação, e eu parei.", Gone,
                FormatAgain + " Se outro pendrive ou cartão foi colocado no lugar, confira também os arquivos dele."
                + " Se ninguém mexeu nele, o pendrive pode ser falsificado ou com defeito: use outro e não confie nele para guardar arquivos.", details);
        if (run.Touched && e is VolumeInUseException)
            return new(
                "O Windows não deixou terminar a formatação. Outro programa pode estar usando o pendrive." + (programs is null ? "" : $" Pode ser: {programs}."),
                Gone,
                (programs is null
                    ? "Feche os programas que mostram temperatura, saúde ou espaço dos discos e as janelas do Explorador de Arquivos abertas no pendrive"
                    : $"Feche {programs}, inclusive o ícone perto do relógio,")
                + " e formate outra vez. Se repetir, reinicie o PC, formate antes de abrir outros programas e veja se o antivírus avisou de algum bloqueio.",
                details);
        if (run.Touched)
            return new(
                run.Stage switch
                {
                    FormatStage.Partitioning => "A gravação da nova tabela de partições falhou. O pendrive pode ter sido desconectado.",
                    FormatStage.Formatting => "A formatação parou no meio. O pendrive pode ter sido desconectado.",
                    FormatStage.Folders => "O pendrive foi formatado, mas não consegui criar as pastas nele.",
                    _ => "O pendrive foi formatado, mas não consegui conferir o resultado.",
                },
                Gone, FormatAgain, details);

        if (e is DiskUntouchedException)
            return new(
                "Parei antes de gravar: não consegui confirmar que este é o pendrive escolhido.", Intact,
                "Desconecte o pendrive, conecte de novo, atualize a lista e escolha ele outra vez.", details) { Untouched = true };

        if (e is VolumeInUseException)
            return new(
                "O pendrive está em uso por outro programa." + (programs is null ? "" : $" Pode ser: {programs}."), Intact,
                "Feche os arquivos e programas que usam o pendrive e as janelas do Explorador de Arquivos abertas nele, e tente de novo.", details) { Untouched = true };

        if (run.Stage == FormatStage.Locking)
            return new(
                "Não consegui ler ou abrir o pendrive para reservar ele.", Intact,
                "Desconecte o pendrive, conecte de novo, atualize a lista e tente outra vez. Se repetir, tente outra porta USB.", details) { Untouched = true };

        return new(
            "Não consegui conferir o pendrive antes de formatar.", Intact,
            "Desconecte o pendrive, conecte de novo, atualize a lista e tente outra vez.", details) { Untouched = true };
    }

    private static DiskFormatException Swapped(string safe, string details) =>
        Fail("O pendrive conectado agora não é o mesmo que foi escolhido, ou foi desconectado.", safe,
            safe == Intact ? "Atualize a lista, confira o pendrive e escolha ele de novo." : FormatAgain, details);

    private static DiskFormatException Fail(string what, string safe, string @do, string details) =>
        new(new DiskFailure(what, safe, @do, details) { Untouched = safe == Intact });

    private static string Technical(Exception e)
    {
        var text = $"{e.GetType().Name} 0x{e.HResult:X8}: {e.Message}";
        return e.InnerException is null ? text : $"{text} <- {Technical(e.InnerException)}";
    }

    private sealed class RunState(DiskFormatter owner, DiskIdentity expected, ProfileId profile, IProgress<FormatProgress>? progress)
    {
        public DiskIdentity Expected { get; } = expected;
        public ProfileId Profile { get; } = profile;
        public DiskInfo? Disk { get; set; }
        public FormatStage Stage { get; private set; }

        /// <summary>True from right before the first write on. Decides what the user is told about the old contents.</summary>
        public bool Touched { get; set; }

        public void Enter(FormatStage stage, double percent, string text)
        {
            Stage = stage;
            Log(text);
            Report(percent, text);
        }

        public void Log(string result) => owner._log.Write(Disk, Expected, Profile, Stage, result);

        public void Report(double percent, string text)
        {
            try
            {
                progress?.Report(new(Stage, percent, text));
            }
            catch (Exception)
            {
                // A closed window must not interrupt a drive that is already being written.
            }
        }
    }

    private sealed class StepPercent(RunState run, double from, double to, string text) : IProgress<double>
    {
        public void Report(double value) => run.Report(from + (to - from) * Math.Clamp(value, 0, 1), text);
    }
}
