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
    private static string PcSafe => Texts.DiskFormatter_PcSafe;
    private static string Intact => Texts.DiskFormatter_Intact + PcSafe;
    // After the first write the disk may be a stick, a card or a hard disk: these say "disco".
    private static string Gone => Texts.DiskFormatter_Gone + PcSafe;
    private static string FormatAgain => Texts.DiskFormatter_FormatAgain;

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
    /// <param name="eraseApaMark">
    /// The person saw the refusal for a disk in the classic PS2 format and checked the box to erase it too: the
    /// <see cref="DiskFailure.ApaMark"/> of that refusal. A disk in that format stops the formatting before any write in
    /// every goal unless its block 0 has this very mark. On a disk without the format it changes nothing.
    /// </param>
    public DiskReadBack Run(DiskIdentity expected, ProfileId profile, IProgress<FormatProgress>? progress, CancellationToken ct, string? eraseApaMark = null)
    {
        var run = new RunState(this, expected, profile, progress) { EraseApaMark = eraseApaMark };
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
            // Kind, stage and details first: they read the same in any language; then the text the person saw.
            run.Log($"falhou [{failure.Kind}, {run.Stage}, {failure.Details}]: {failure.What} {failure.Safe}");
            if (known is not null) throw;
            throw new DiskFormatException(failure, e);
        }
    }

    private DiskReadBack Run(RunState run, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        run.Report(0, Texts.DiskFormatter_Checking);
        var disk = Find(run.Expected, _catalog.List()) ?? throw Swapped(Intact, Texts.DiskFormatter_Run);
        run.Disk = disk;
        run.Log("Conferindo o pendrive");
        var profile = Profile(run.Profile);
        // With the size limit of the goal; the buses are the same for every goal.
        if (DiskPolicy.WhyNot(disk, _paths, profile, _allowVirtual) is { } refusal)
            throw Fail(refusal, Intact, Texts.DiskFormatter_Run2, "DiskPolicy");
        var plan = Plan(disk, profile);

        var formatFrom = plan.UseOwnFat32 ? 80 : 10;

        run.Enter(FormatStage.Locking, 3, Texts.DiskFormatter_Run3, Logged(FormatStage.Locking, plan.UseOwnFat32));
        using (_ops.LockVolumes(disk))
        {
            // The locked volumes cannot be read now, so only facts that do not depend on them are compared.
            if (Find(run.Expected, _catalog.List()) is not { } again
                || again.BusType != disk.BusType || again.IsSystem is not false || again.IsBoot is not false || again.IsReadOnly is not false)
                throw Swapped(Intact, Texts.DiskFormatter_Run4);
            ct.ThrowIfCancellationRequested();
            RequireNoApa(run, disk, profile);
            ct.ThrowIfCancellationRequested();

            // Our own FAT32 is written in this step, before the table; Windows formats in the next one.
            var writing = plan.UseOwnFat32 ? Texts.DiskFormatter_Run5 : Texts.DiskFormatter_Run6;
            run.Enter(FormatStage.Partitioning, 6, writing, Logged(FormatStage.Partitioning, plan.UseOwnFat32));
            run.Log("vai apagar");
            run.Touched = true;
            try
            {
                _ops.WriteSinglePartition(disk, plan, new StepPercent(run, 6, formatFrom, writing));
            }
            catch (DiskUntouchedException)
            {
                run.Touched = false;
                throw;
            }
        }

        // From here on the old contents are gone: stopping halfway would only leave a useless drive, so no cancelling.
        RequireSameDisk(run.Expected);
        var formatting = plan.UseOwnFat32 ? Texts.DiskFormatter_Run7 : Texts.DiskFormatter_Formatting;
        run.Enter(FormatStage.Formatting, formatFrom, formatting, Logged(FormatStage.Formatting, plan.UseOwnFat32));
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
        run.Enter(FormatStage.Folders, 88, Texts.DiskFormatter_Run8, Logged(FormatStage.Folders, plan.UseOwnFat32));
        foreach (var folder in plan.Profile.Folders) Directory.CreateDirectory(Path.Combine(root, folder));

        run.Enter(FormatStage.Verifying, 92, Texts.DiskFormatter_Run9, Logged(FormatStage.Verifying, plan.UseOwnFat32));
        var read = _ops.ReadBack(disk.Number);
        Verify(read.Layout, plan, root);
        TryTestFile(root);

        run.Enter(FormatStage.Done, 100, Texts.DiskFormatter_Done, Logged(FormatStage.Done, plan.UseOwnFat32));
        run.Log($"pronto em {root}");
        return read;
    }

    /// <summary>
    /// Every goal, with the volumes locked and before the first write. A disk in the classic PS2 format looks empty to
    /// Windows: stop unless the person allowed to erase this very block 0 (<see cref="ApaHeader.Mark"/>). Not being able
    /// to read is also a stop.
    /// </summary>
    private void RequireNoApa(RunState run, DiskInfo disk, FormatProfile profile)
    {
        // The goal for the internal hard disk speaks of "HD"; the others do not know what is in the adapter: "disco".
        var hdd = profile.AllowsGpt;
        var thing = hdd ? Texts.DiskFormatter_ThingHdd : Texts.DiskFormatter_ThingDisk;
        var intact = hdd ? HddIntact : DiskIntact;
        string? mark;
        try
        {
            var start = _ops.ReadFirstSector(disk);
            if (start.Length < ApaHeader.MarkedBytes) throw new IOException(TextFormat.With(Texts.DiskFormatter_RequireNoApa, start.Length));
            mark = ApaHeader.IsIn(start) ? ApaHeader.Mark(start) : null;
        }
        catch (Exception e)
        {
            throw Fail(TextFormat.With(Texts.DiskFormatter_RequireNoApa2, thing), intact,
                TextFormat.With(Texts.DiskFormatter_RequireNoApa3, thing), Technical(e));
        }
        if (mark is null) return;
        if (run.EraseApaMark == mark)
        {
            run.Log("formato clássico do PS2 encontrado; a pessoa marcou para apagar este bloco 0");
            return;
        }
        run.Log("formato clássico do PS2 encontrado; parou sem gravar");
        throw new DiskFormatException(new DiskFailure(
            TextFormat.With(Texts.DiskFormatter_RequireNoApa4, thing), intact,
            Texts.DiskFormatter_RequireNoApa5,
            run.EraseApaMark is null
                ? Texts.DiskFormatter_RequireNoApa6
                : Texts.DiskFormatter_RequireNoApa7)
            { Untouched = true, Kind = FailureKind.ApaFound, ApaMark = mark });
    }

    private static string HddIntact => Texts.DiskFormatter_HddIntact + PcSafe;
    private static string DiskIntact => Texts.DiskFormatter_DiskIntact + PcSafe;

    private static FormatProfile Profile(ProfileId id) =>
        FormatProfile.All.SingleOrDefault(p => p.Id == id)
        ?? throw Fail(Texts.DiskFormatter_Profile, Intact, Texts.DiskFormatter_Profile2, $"ProfileId {(int)id}");

    private static FormatPlan Plan(DiskInfo disk, FormatProfile profile)
    {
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
            throw Fail(e.Message, Intact, Texts.DiskFormatter_Plan, Technical(e));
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
            if (found.Count > 0) throw Swapped(Gone, Texts.DiskFormatter_RequireSameDisk);
            if (waits == MaxWaits)
                throw Swapped(Gone, Texts.DiskFormatter_RequireSameDisk2 + (error is null ? "" : " " + Technical(error)));
            _pause(Wait);
        }
    }

    private static void Verify(ActualLayout a, FormatPlan p, string root)
    {
        // What Windows reads back is either MBR or GPT; an MBR plan keeps the words it always had.
        Check(Texts.DiskFormatter_Verify, p.UseGpt ? "GPT" : "MBR", a.IsMbr ? "MBR" : p.UseGpt ? "GPT" : Texts.DiskFormatter_OtherTable);
        Check(Texts.DiskFormatter_Verify2, 1, a.PartitionCount);
        if (p.UseGpt)
            Check(Texts.DiskFormatter_Verify3, DiskNative.BasicData.ToString("B"), a.PartitionType?.ToString("B") ?? Texts.DiskFormatter_NoPartitionType);
        else
        {
            Check(Texts.DiskFormatter_Verify3, p.Profile.MbrType, a.MbrType);
            Check(Texts.DiskFormatter_Verify3, Texts.DiskFormatter_NoPartitionType, a.PartitionType?.ToString("B") ?? Texts.DiskFormatter_NoPartitionType);
        }
        Check(Texts.DiskFormatter_Verify4, false, a.IsActive);
        Check(Texts.DiskFormatter_Verify5, p.OffsetBytes, a.OffsetBytes);
        Check(Texts.DiskFormatter_Verify6, p.Profile.FileSystem, a.FileSystem);
        Check(Texts.DiskFormatter_Verify7, p.ClusterBytes, a.ClusterBytes);
        Check(Texts.DiskFormatter_Verify8, p.Profile.Label, a.Label);
        Check(Texts.DiskFormatter_Verify9, root.ToUpperInvariant(), a.Root.ToUpperInvariant());

        static void Check<T>(string field, T expected, T found)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, found))
                throw Fail(TextFormat.With(Texts.DiskFormatter_Check, field), Gone, FormatAgain,
                    TextFormat.With(Texts.DiskFormatter_CheckDetails, field, expected, found));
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
                throw Fail(Texts.DiskFormatter_TryTestFile, Gone,
                    Texts.DiskFormatter_TryTestFile2, Texts.DiskFormatter_TryTestFile3);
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
                Texts.DiskFormatter_Explain, Gone,
                FormatAgain + Texts.DiskFormatter_Explain2, details);
        if (run.Touched && e is VolumeInUseException)
            return new(
                Texts.DiskFormatter_Explain3 + (programs is null ? "" : TextFormat.With(Texts.DiskFormatter_MayBe, programs)),
                Gone,
                (programs is null
                    ? Texts.DiskFormatter_Explain4
                    : TextFormat.With(Texts.DiskFormatter_Explain5, programs))
                + Texts.DiskFormatter_Explain6,
                details);
        if (run.Touched)
            return new(
                run.Stage switch
                {
                    FormatStage.Partitioning => Texts.DiskFormatter_Explain7,
                    FormatStage.Formatting => Texts.DiskFormatter_Explain8,
                    FormatStage.Folders => Texts.DiskFormatter_Explain9,
                    _ => Texts.DiskFormatter_Explain10,
                },
                Gone, FormatAgain, details);

        if (e is DiskUntouchedException)
            return new(
                Texts.DiskFormatter_Explain11, Intact,
                Texts.DiskFormatter_Explain12, details) { Untouched = true };

        if (e is VolumeInUseException)
            return new(
                Texts.DiskFormatter_Explain13 + (programs is null ? "" : TextFormat.With(Texts.DiskFormatter_MayBe, programs)), Intact,
                Texts.DiskFormatter_Explain14, details) { Untouched = true };

        if (run.Stage == FormatStage.Locking)
            return new(
                Texts.DiskFormatter_Explain15, Intact,
                Texts.DiskFormatter_Explain16, details) { Untouched = true };

        return new(
            Texts.DiskFormatter_Explain17, Intact,
            Texts.DiskFormatter_Explain18, details) { Untouched = true };
    }

    private static DiskFormatException Swapped(string safe, string details) =>
        Fail(Texts.DiskFormatter_Swapped, safe,
            safe == Intact ? Texts.DiskFormatter_Swapped2 : FormatAgain, details);

    private static DiskFormatException Fail(string what, string safe, string @do, string details) =>
        new(new DiskFailure(what, safe, @do, details) { Untouched = safe == Intact || safe == HddIntact || safe == DiskIntact });

    /// <summary>The line of each stage in discos.log: fixed and in Portuguese, whatever the language of the screen.</summary>
    private static string Logged(FormatStage stage, bool ownFat32) => stage switch
    {
        FormatStage.Locking => "Reservando o pendrive",
        FormatStage.Partitioning => ownFat32 ? "Apagando e gravando o FAT32" : "Gravando a nova tabela de partições",
        FormatStage.Formatting => ownFat32 ? "Esperando o Windows abrir o pendrive" : "Formatando",
        FormatStage.Folders => "Criando as pastas",
        FormatStage.Verifying => "Conferindo o resultado",
        FormatStage.Done => "Pronto",
        _ => stage.ToString(),
    };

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
        public string? EraseApaMark { get; init; }

        /// <summary>True from right before the first write on. Decides what the user is told about the old contents.</summary>
        public bool Touched { get; set; }

        /// <param name="text">What the screen shows, in its language.</param>
        /// <param name="logged">What discos.log keeps: always the same Portuguese line (see <see cref="Logged"/>).</param>
        public void Enter(FormatStage stage, double percent, string text, string logged)
        {
            Stage = stage;
            Log(logged);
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
