using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Client;

/// <summary>
/// Runs the stick-update job and keeps its progress in <see cref="JobStore"/>, so a crash or a closed window never
/// loses track of the games that were on the stick. In "Manter alguns": backup → check → manifest → format (only through
/// <see cref="IFormatStep"/>) → <see cref="ContinueAfterFormatAsync"/>. The state is saved before each stage and after
/// each item. Interrupted while formatting, the job never formats by itself: it waits for "Formatar de novo".
/// </summary>
public sealed class ClientJobRunner(JobStore store, BackupRegistry registry, ClientPorts ports)
{
    internal const string NoJobText = "Não há trabalho pela metade.";
    internal const string JobPendingText = "Há um trabalho pela metade. Clique em Continuar para terminá-lo ou em Descartar antes de começar outro.";
    internal const string NoBackupDriveText = "Escolha a unidade onde o backup vai ficar e clique em Começar de novo.";
    internal const string StickChangedText = "O pendrive mudou desde a leitura. Volte ao passo 1.";
    internal const string OtherStickText = "Este não é o pendrive do trabalho. Coloque o pendrive {0} e escolha-o no topo.";
    internal const string UnprovenStickText = "Não consegui confirmar que este é o pendrive do trabalho. Coloque o pendrive {0}, escolha-o no topo e clique em Continuar; se não der certo, clique em Descartar e comece de novo.";
    internal const string BackupFailedText = "Não consegui gravar o backup em {0}: {1}. O pendrive não foi alterado. Confira a unidade de backup e clique em Continuar.";
    internal const string MismatchText = "A cópia de {0} no backup não confere. Nada foi formatado. Clique em Continuar para copiar de novo.";
    internal const string IncompleteText = "O backup em {0} não tem tudo o que devia. Nada foi formatado. Clique em Continuar para copiar o que falta.";
    internal const string ReadyToFormatText = "O backup está guardado e conferido em {0}. Clique em Formatar quando quiser.";
    internal const string NotFormattedText = "A formatação não aconteceu e o pendrive não foi alterado. O backup está guardado. Clique em Formatar quando quiser.";
    internal const string FormatAgainText = "O backup está guardado e conferido em {0}. Escolha o pendrive no topo e clique em Formatar de novo.";
    internal const string InterruptedText = "A formatação não terminou.";
    internal const string BackupMissingText = "Não encontrei a pasta do backup ({0}). Conecte a unidade do backup e clique em Continuar.";
    internal const string BackupBrokenText = "O backup em {0} está incompleto ou foi mexido, e o trabalho parou aqui. Não apague essa pasta: confira a unidade do backup e clique em Continuar.";
    internal const string BackupReadFailedText = "Não consegui ler {0} do pendrive: {1}. O pendrive não foi alterado. Confira se ele está bem conectado e clique em Continuar. Se o erro se repetir, clique em Descartar, leia o pendrive de novo e desmarque {0}.";
    internal const string BackupRefusedText = "Não consegui guardar {0} no backup. {1} O pendrive não foi alterado. Clique em Descartar, leia o pendrive de novo e desmarque {0}.";
    internal const string OutsideBackupText = "{0} não fica dentro do pendrive e não pode ir para o backup. O pendrive não foi alterado. Clique em Descartar e leia o pendrive de novo.";
    internal const string StickUnreadableText = "Não consegui ler o pendrive: {0}. Confira se ele está conectado e tente de novo.";
    internal const string DrivesUnreadableText = "Não consegui ler o pendrive ou a unidade do backup: {0}. Confira se os dois estão conectados e tente de novo.";
    internal const string StickNotPreparedText = "Não consegui preparar o pendrive: {0}. Confira o pendrive e clique em Continuar.";
    internal const string BackupListBusyText = "Não consegui abrir a lista de backups do programa. O pendrive não foi alterado. Feche outras janelas do PS2 Kit, espere um instante e clique em Começar de novo.";
    internal const string FormattedUnreadableText = "O pendrive foi formatado, mas não consegui lê-lo: {0}. O backup está guardado e conferido em {1}. Confira se o pendrive está conectado e clique em Continuar.";

    private const string CopyingText = "Guardando no backup: {0}";
    private const string VerifyingText = "Conferindo o backup";
    private const int ManifestVersion = 1;

    private readonly BackupWriter _writer = new();

    /// <summary>Runs right after each save of the job (tests use it to look at, or break, the job between steps).</summary>
    internal Action<JobState>? AfterSave { get; set; }

    /// <summary>The half-done job, if any.</summary>
    public JobState? Pending => store.Load();

    /// <summary>
    /// A job file that could not be read and was set aside, with the backup folders a job was still using (the
    /// games that were on the stick may be only there). Null when there is none. Nothing is deleted or freed.
    /// </summary>
    public UnreadableJob? Unreadable()
    {
        var pending = store.Load();   // sets a bad file aside, so it is named below
        if (store.UnreadableFile() is not { } aside) return null;
        var folders = registry.Entries().Where(e => e.JobId is not null && e.JobId != pending?.Id)
            .Select(e => e.Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new UnreadableJob(aside, folders);
    }

    public async Task<JobOutcome> StartAsync(ClientPlan plan, string? backupDriveRoot, IFormatStep? format,
        IProgress<JobProgress>? p, CancellationToken ct)
    {
        if (store.Load() is not null) return Stop(JobPendingText);
        if (plan.Problems.Count > 0) return Stop(plan.Problems[0]);

        if (!plan.Formats)
        {
            // "Somente adicionar": no backup and no formatting. The stick was just read (an unknown serial is accepted
            // here), but a known serial that differs means another stick: nothing is written.
            try
            {
                var serial = ports.Volumes.Read(plan.Stick.Root).Serial;
                if (serial is not null && plan.Stick.Serial is not null && serial != plan.Stick.Serial)
                    return Stop(string.Format(OtherStickText, plan.Stick.Label));
            }
            catch (IOException e)
            {
                return Stop(Said(e, StickUnreadableText));
            }
            var direct = new JobState(NewId(), plan, JobStage.Start, plan.Stick.Root, ports.UtcNow()) { SerialBefore = plan.Stick.Serial };
            Save(direct);
            return await ContinueAfterFormatAsync(direct, p, ct);
        }

        if (string.IsNullOrWhiteSpace(backupDriveRoot)) return Stop(NoBackupDriveText);
        StickFacts now;
        StickFacts backup;
        try
        {
            now = ports.Volumes.Read(plan.Stick.Root);
            // Formatting needs proof that it is the stick that was read: an unknown serial proves nothing.
            if (now.Serial is null || plan.Stick.Serial is null) return Stop(string.Format(UnprovenStickText, plan.Stick.Label));
            if (now.Serial != plan.Stick.Serial) return Stop(StickChangedText);
            if (BackupDrivePolicy.WhyNot(backupDriveRoot, plan.Stick.Root, ports.Disks) is { } why) return Stop(why);
            backup = ports.Volumes.Read(backupDriveRoot);
        }
        catch (IOException e)
        {
            return Stop(Said(e, DrivesUnreadableText));
        }
        if (BackupDrivePolicy.WhyNotFileSystem(backup.FileSystem, plan.LargestBackupFileBytes) is { } fs) return Stop(fs);
        if (BackupDrivePolicy.WhyNotEnough(backupDriveRoot, backup.FreeBytes, plan.BackupBytes) is { } room) return Stop(room);

        var started = ports.UtcNow();
        string folder;
        try
        {
            folder = BackupWriter.CreateFolder(backupDriveRoot, plan.Stick.Label, started.ToLocalTime());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Stop(string.Format(BackupFailedText, backupDriveRoot, Why(e)));
        }

        var state = new JobState(NewId(), plan, JobStage.BackingUp, plan.Stick.Root, started)
        {
            BackupFolder = folder,
            BackupId = NewId(),
            SerialBefore = plan.Stick.Serial,
        };
        // Games and size from the plan; the manifest written after the check is the authority (ruling F9).
        try
        {
            registry.Add(new BackupEntry(state.BackupId!, folder, started, plan.Stick.Label, plan.Staying.Count, plan.BackupBytes) { JobId = state.Id });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without its record the backup could never be told apart later: nothing starts. The folder is still empty.
            try { Directory.Delete(folder); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* an empty folder stays */ }
            return Stop(BackupListBusyText);
        }
        Save(state);
        return await BackUpAsync(state, format, p, ct);
    }

    public async Task<JobOutcome> ResumeAsync(string stickRoot, IFormatStep? format, IProgress<JobProgress>? p, CancellationToken ct)
    {
        var state = store.Load();
        if (state is null) return Stop(NoJobText);
        if (!state.Plan.Formats)
        {
            // "Somente adicionar" writes on the stick: it must be provably the same stick.
            if (WhyNotSameStick(state, stickRoot) is { } notSame) return Stop(notSame);
            return await ContinueAfterFormatAsync(OnRoot(state, stickRoot), p, ct);
        }

        if (state.Stage < JobStage.Formatting)
        {
            // Before formatting the serial proves it is the same stick; unknown on either side proves nothing.
            if (WhyNotSameStick(state, stickRoot) is { } notSame) return Stop(notSame);
            var folder = state.BackupFolder!;
            if (!Directory.Exists(folder)) return Stop(string.Format(BackupMissingText, folder));

            if (state.Stage == JobStage.BackupVerified)
            {
                // The manifest must still be ours and every file there with its size, before anything else.
                if (CheckBackupKept(state) is { } gone) return Stop(gone);
                state = OnRoot(state, stickRoot);
                // The backup may have been touched since the check: reread it (backup side, by checksum) before formatting.
                var bad = await _writer.VerifyAsync(stickRoot, folder, state.BackedUp, stickSide: false, VerifyProgress(p), ct);
                if (bad.Count > 0) return Mismatch(state, bad);
                return await FormatAsync(state, format, p, ct);
            }
            state = OnRoot(state, stickRoot);

            DeleteLeftovers(folder);
            return await BackUpAsync(state with { Stage = JobStage.BackingUp }, format, p, ct);
        }

        if (state.Stage == JobStage.Formatting)
        {
            // Nobody knows how far the formatting went: never format by itself, and the serial proves nothing here.
            if (format is null) return Waiting(state, InterruptedText);
            if (CheckBackupKept(state) is { } why) return Stop(why);
            return await FormatAsync(state, format, p, ct, afterInterruption: true);
        }

        if (state.SerialAfter is not { } after)
        {
            // Formatted, but the new serial was never read: nothing proves which stick this is. Same as an interrupted
            // formatting: nothing is written, only an explicit "Formatar de novo" goes on.
            if (format is null) return Waiting(state, InterruptedText);
            if (CheckBackupKept(state) is { } why) return Stop(why);
            return await FormatAsync(state, format, p, ct, afterInterruption: true);
        }
        try
        {
            if (ports.Volumes.Read(stickRoot).Serial != after) return Stop(string.Format(OtherStickText, state.Plan.Stick.Label));
        }
        catch (IOException e)
        {
            return Stop(Said(e, StickUnreadableText));
        }
        if (CheckBackupKept(state) is { } broken) return Stop(broken);
        return await ContinueAfterFormatAsync(OnRoot(state, stickRoot), p, ct);
    }

    /// <summary>
    /// Forgets the job (only its file). Never touches the backup itself. Before formatting the backup is freed for the
    /// cleanup; from <see cref="JobStage.Formatting"/> on it may hold the only copy of the games that were on the stick, so it is
    /// marked as unrestored and the cleanup never offers it.
    /// </summary>
    public void Discard()
    {
        var s = store.Load();
        if (s?.BackupId is { } id)
        {
            if (s.Plan.Formats && s.Stage >= JobStage.Formatting) registry.MarkUnrestored(id);
            registry.ClearJob(id);
        }
        store.Delete();
    }

    /// <summary>What "Descartar" means for this job, naming the backup folder (ruling F10).</summary>
    public static string DiscardText(JobState s)
    {
        if (s.BackupFolder is not { } folder)
            return "O trabalho pela metade será esquecido e nada mais será feito no pendrive.";
        if (s.Stage < JobStage.BackupVerified)
            return $"O trabalho pela metade será esquecido. A cópia incompleta do backup fica em {folder}; o programa não vai apagá-la, então apague a pasta à mão quando não precisar mais dela.";
        if (s.Stage == JobStage.BackupVerified)
            return $"O trabalho será esquecido e o pendrive fica como está. O backup fica guardado em {folder} e entra na limpeza de backups depois de 1 dia.";
        return $"Os jogos do pendrive podem estar só no backup, em {folder}. O trabalho será esquecido e o backup fica guardado; a limpeza de backups nunca vai oferecê-lo. Depois que os jogos estiverem de volta no pendrive, apague essa pasta à mão.";
    }

    // ---- backup ----

    private sealed record Work(string Key, string Name, long Bytes, Func<IProgress<CopyProgress>?, CancellationToken, Task<BackupItem>> Copy);

    /// <summary>
    /// Everything that goes to the backup, in order: games, their art, OPL folders (with <c>POPS</c> the art of the PS1
    /// games, with <c>APPS</c> the list of apps at the root), kept strays.
    /// </summary>
    private List<Work> WorkOf(JobState s)
    {
        var plan = s.Plan;
        var root = s.StickRoot;
        var folder = s.BackupFolder!;
        var list = new List<Work>();
        foreach (var g in plan.Staying)
        {
            var game = OnStick(g.Game, plan.Stick.Root, root);
            list.Add(new Work(g.Key, g.Game.Title, g.Game.SizeBytes,
                (pr, ct) => _writer.CopyGameAsync(root, folder, game, g.Key, pr, ct)));
        }
        foreach (var code in plan.Staying.Select(g => g.Game.Code).OfType<GameCode>().DistinctBy(c => c.Value))
            list.Add(new Work("art:" + code.Value, "artes de " + code.Value, 0, (_, ct) => _writer.CopyArtAsync(root, folder, code, ct)));
        foreach (var f in plan.KeptFolders)
            list.Add(new Work("opl:" + f.Name, "pasta " + f.Name, f.SizeBytes,
                (pr, ct) => _writer.CopyTreeAsync(root, folder, f.Name, BackupItemKind.OplFolder, pr, ct)));
        // What belongs to a kept folder but lives outside it (B-02): without it the PS1 games come back without art and
        // the apps come back without their list.
        if (Keeps(plan, "POPS"))
            list.Add(new Work(BackupWriter.Ps1ArtKey, Ps1ArtName, 0, (_, ct) => _writer.CopyPs1ArtAsync(root, folder, ct)));
        if (Keeps(plan, "APPS") && !plan.KeptStrays.Any(x => string.Equals(x.RelativePath, StickExam.AppsListFile, StringComparison.OrdinalIgnoreCase)))
            list.Add(new Work("stray:" + StickExam.AppsListFile, StickExam.AppsListFile, 0,
                (_, ct) => _writer.CopyOptionalFileAsync(root, folder, StickExam.AppsListFile, ct)));
        foreach (var x in plan.KeptStrays)
            list.Add(new Work("stray:" + x.RelativePath, x.RelativePath, x.SizeBytes,
                (pr, ct) => _writer.CopyTreeAsync(root, folder, x.RelativePath, BackupItemKind.Stray, pr, ct)));
        return list;
    }

    private const string Ps1ArtName = "artes dos jogos de PS1";

    private static bool Keeps(ClientPlan plan, string folder) =>
        plan.KeptFolders.Any(f => string.Equals(f.Name, folder, StringComparison.OrdinalIgnoreCase));

    private async Task<JobOutcome> BackUpAsync(JobState state, IFormatStep? format, IProgress<JobProgress>? p, CancellationToken ct)
    {
        var folder = state.BackupFolder!;
        var work = WorkOf(state);
        long total = Math.Max(1, work.Sum(w => w.Bytes));
        long before = work.Where(w => Has(state, w.Key)).Sum(w => w.Bytes);

        foreach (var w in work)
        {
            if (Has(state, w.Key)) continue;   // copied before a crash or a stop: never copied twice
            ct.ThrowIfCancellationRequested();
            var text = string.Format(CopyingText, w.Name);
            p?.Report(new JobProgress(JobStage.BackingUp, text, Percent(before, total)));
            long start = before;
            var relay = p is null ? null : new Relay<CopyProgress>(c =>
                p.Report(new JobProgress(JobStage.BackingUp, text, Percent(start + Math.Min(c.BytesDone, w.Bytes), total))));
            BackupItem item;
            try
            {
                item = await w.Copy(relay, ct);
            }
            catch (StickReadException e)
            {
                // The stick's side: the backup drive is fine. "Continuar" only helps when the stick comes back readable.
                return Stop(string.Format(BackupReadFailedText, w.Name, Why(e)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Stop(string.Format(BackupFailedText, folder, Why(e)));
            }
            catch (InvalidOperationException e)
            {
                // The item itself cannot go to the backup (no code, not in ul.cfg, a second game of one code): "Continuar" would only repeat it.
                return Stop(string.Format(BackupRefusedText, w.Name, Said(e)));
            }
            catch (ArgumentException)
            {
                // A path of the plan that is not inside the stick (BackupWriter refuses it): nothing was written for it.
                return Stop(string.Format(OutsideBackupText, w.Name));
            }
            state = state with { BackedUp = [.. state.BackedUp.Where(i => i.Key != item.Key), item] };
            Save(state);
            before += w.Bytes;
        }
        return await VerifyAndSealAsync(state, work, format, p, ct);
    }

    /// <summary>Checks every kept item against the stick, then writes the manifest. Nothing is formatted unless both succeed.</summary>
    private async Task<JobOutcome> VerifyAndSealAsync(JobState state, List<Work> work, IFormatStep? format,
        IProgress<JobProgress>? p, CancellationToken ct)
    {
        var folder = state.BackupFolder!;
        if (work.Any(w => !Has(state, w.Key))) return Stop(string.Format(IncompleteText, folder));

        var bad = await _writer.VerifyAsync(state.StickRoot, folder, state.BackedUp, stickSide: true, VerifyProgress(p), ct);
        if (bad.Count > 0) return Mismatch(state, bad);

        var plan = state.Plan;
        var manifest = new BackupManifest(BackupManifest.ProgramMark, ManifestVersion, state.BackupId!, ports.UtcNow(), plan.Stick,
            plan.Profile ?? ClientPlanner.DefaultProfile(plan.Stick.FileSystem), state.BackedUp) { JobId = state.Id };
        try
        {
            BackupWriter.WriteManifest(folder, manifest);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Stop(string.Format(BackupFailedText, folder, Why(e)));
        }

        state = state with { Stage = JobStage.BackupVerified };
        Save(state);
        return await FormatAsync(state, format, p, ct);
    }

    /// <summary>Drops the items that do not match (so "Continuar" copies them again) and stops.</summary>
    private JobOutcome Mismatch(JobState state, IReadOnlyList<string> badKeys)
    {
        var names = WorkOf(state).ToDictionary(w => w.Key, w => w.Name);
        var bad = badKeys.ToHashSet();
        Save(state with { Stage = JobStage.BackingUp, BackedUp = state.BackedUp.Where(i => !bad.Contains(i.Key)).ToList() });
        var list = string.Join(", ", badKeys.Select(k => names.TryGetValue(k, out var n) ? n : k));
        return Stop(string.Format(MismatchText, list));
    }

    // ---- formatting ----

    /// <param name="afterInterruption">
    /// The stick may already have been erased by an earlier formatting (or its serial is unknown): once
    /// <see cref="JobStage.Formatting"/> is saved the job stays there until <see cref="JobStage.Formatted"/>, whatever this
    /// attempt answers.
    /// </param>
    private async Task<JobOutcome> FormatAsync(JobState state, IFormatStep? format, IProgress<JobProgress>? p, CancellationToken ct,
        bool afterInterruption = false)
    {
        if (format is null) return new JobOutcome.WaitingForFormat(string.Format(ReadyToFormatText, state.BackupFolder));

        // Whatever came back before this formatting is erased by it: nothing counts as done any more (B-01).
        state = state with { Stage = JobStage.Formatting, Done = NothingDone() };
        Save(state);
        FormatStepOutcome outcome;
        try
        {
            var relay = new Relay<FormatProgress>(f => p?.Report(new JobProgress(JobStage.Formatting, f.Text, f.Percent)));
            outcome = await format.RunAsync(relay, ct);
        }
        catch (OperationCanceledException)
        {
            // Cancelled in time: this attempt erased nothing. An earlier one may have, so then it stays Formatting.
            Save(afterInterruption ? state : state with { Stage = JobStage.BackupVerified });
            throw;
        }

        switch (outcome)
        {
            case FormatStepOutcome.Formatted f:
                return await AfterFormattedAsync(state, f.NewRoot, p, ct);
            case FormatStepOutcome.Failed { Failure.Untouched: false } failed:
                return Waiting(state, failed.Failure.What, failed.Failure);   // may have erased something: stays Formatting
            case var _ when afterInterruption:
                return Waiting(state, InterruptedText, (outcome as FormatStepOutcome.Failed)?.Failure);   // nothing new erased, but the stick is not as it was
            default:   // Declined, or failed without touching the stick: the reason travels when there is one
                Save(state with { Stage = JobStage.BackupVerified });
                return new JobOutcome.WaitingForFormat(NotFormattedText) { Failure = (outcome as FormatStepOutcome.Failed)?.Failure };
        }
    }

    private async Task<JobOutcome> AfterFormattedAsync(JobState state, string newRoot, IProgress<JobProgress>? p, CancellationToken ct)
    {
        uint? serial = null;
        string? unreadable = null;
        try { serial = ports.Volumes.Read(newRoot).Serial; }
        catch (IOException e) { unreadable = Why(e); }

        state = state with { Stage = JobStage.Formatted, StickRoot = newRoot, SerialAfter = serial, Done = NothingDone() };
        Save(state);
        var folder = state.BackupFolder!;
        if (serial is not null && BackupWriter.ReadManifest(folder) is { } m)
        {
            try { BackupWriter.WriteManifest(folder, m with { SerialAfter = serial }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The job file already has the new serial; the manifest only repeats it for the backup list.
            }
        }
        if (unreadable is not null) return Stop(string.Format(FormattedUnreadableText, unreadable, folder));
        return await ContinueAfterFormatAsync(state, p, ct);
    }

    // ---- after formatting ("Manter alguns") or right away ("Somente adicionar") ----

    internal const string StickGoneText = "O pendrive foi desconectado. Os jogos estão no backup em {0}. Conecte o pendrive e clique em Continuar.";
    internal const string StickGoneAddOnlyText = "O pendrive foi desconectado. Conecte o pendrive e clique em Continuar.";
    internal const string NotInLibraryText = "Não achei {0} no acervo. Conecte a unidade do acervo e adicione o jogo pela tela Jogos.";
    internal const string RestoreMismatchText = "A cópia de {0} no backup não confere com a original, então não voltou para o pendrive.";
    internal const string RestoreBrokenRecordText = "O registro do backup não tem os dados certos de {0} ({1}), então não voltou para o pendrive.";
    internal const string RestoreFailedText = "Não consegui devolver {0} para o pendrive: {1}.";
    internal const string IsoAdviceText = "O backup continua em {0}: não apague essa pasta e grave o jogo a partir dela pela tela Jogos.";
    internal const string UlAdviceText = "O jogo continua na pasta do backup {0}: não apague essa pasta. Para devolvê-lo, copie para o pendrive as partes dele (os arquivos que começam com ul. e têm o código {1}) e o registro dele no ul.cfg, ou faça o trabalho de novo com \"Manter alguns\".";
    internal const string Ps1ArtAdviceText = "Elas continuam na pasta ART dentro do backup, em {0}: não apague essa pasta e copie de lá para a pasta ART do pendrive os arquivos que têm \".ELF_\" no nome.";
    internal const string FileAdviceText = "O backup continua em {0}: não apague essa pasta e copie {1} de lá para o pendrive.";
    internal const string OutsideStickText = "{0} não fica dentro do pendrive, então não foi mexido. Confira o pendrive e faça de novo com \"Somente adicionar\".";
    internal const string UncheckedText = "Não consegui ler o pendrive no fim para conferir o resultado ({0}). O trabalho terminou; conecte o pendrive e confira os jogos pela tela Jogos.";
    internal const string AddFailedText = "Não consegui gravar {0}: {1}. Confira o pendrive e adicione o jogo pela tela Jogos.";
    internal const string SameCodeText = "{0} não foi gravado porque já existe no pendrive um jogo com o mesmo código ({1}), e só um dos dois pode ficar. Se quiser trocar, apague o outro e adicione este pela tela Jogos.";
    internal const string DeleteFailedText = "Não consegui apagar {0}: {1}. Feche os programas que possam estar usando o pendrive e faça de novo com \"Somente adicionar\".";
    internal const string RenameFailedText = "Não consegui trocar o nome de {0}: {1}. Feche os programas que possam estar usando o pendrive e faça de novo com \"Somente adicionar\".";
    internal const string ArtFailedText = "Não consegui gravar as artes de {0}: {1}. Dê dois cliques no jogo na tela Jogos para tentar de novo.";
    internal const string ArtTypesFailedText = "Não consegui gravar estas artes de {0}: {1}. Dê dois cliques no jogo na tela Jogos para tentar de novo.";
    internal const string BackupArtFailedText = "Não consegui devolver as artes do backup para o pendrive: {0}. Elas continuam na pasta ART dentro do backup, em {1}: não apague essa pasta e copie os arquivos dela para a pasta ART do pendrive.";

    private const string RestoringText = "Devolvendo: {0}";
    private const string AddingText = "Gravando: {0}";
    private const string ArtText = "Gravando as artes: {0}";
    private const string DeletingText = "Apagando: {0}";
    private const string RenamingText = "Trocando o nome: {0}";
    private const string CheckingText = "Conferindo o pendrive";
    private const string CheckingBackupText = "Conferindo a cópia de {0} no backup";
    private const string BackupArtKey = "art:backup";

    /// <summary>One run of the stages after formatting: the job as it goes and what failed so far.</summary>
    private sealed class Run(JobState state, IProgress<JobProgress>? progress)
    {
        public JobState State { get; set; } = state;
        public IProgress<JobProgress>? Progress { get; } = progress;
        public List<ItemFailure> Failures { get; } = [];

        /// <summary>Keys of the backed-up items (games, folders, strays) that did not come back in this run.</summary>
        public HashSet<string> Unrestored { get; } = new(StringComparer.Ordinal);

        public void FailRestore(string key, ItemFailure failure)
        {
            Unrestored.Add(key);
            Failures.Add(failure);
        }
        public string Root => State.StickRoot;
        public bool Has(string key) => State.Done.Contains(key);

        /// <summary>Set by <see cref="Gone"/> when another stick is at the job's letter.</summary>
        public bool Swapped { get; set; }

        /// <summary>Set by <see cref="Gone"/> when the stick at the job's letter answers without a serial.</summary>
        public bool Unproven { get; set; }

        /// <summary>PS1 games whose VCD came out in more than one piece in this run, as the report lists them.</summary>
        public List<string> Ps1Fragmented { get; } = [];

        /// <summary>OPL titles of the PS1 games written without a cover in this run (no code, or the cover not written).</summary>
        public List<string> Ps1ArtMissing { get; } = [];

        /// <summary>Code read by the installer in this run, by PS1 game key (the library may not know it).</summary>
        public Dictionary<string, GameCode> Ps1Codes { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// "Manter alguns": restore (largest game first, then OPL folders and kept strays, then the backup's art). "Somente
    /// adicionar": delete what was confirmed, then rename. Both: new games, PS1 games, art, check, done. A failed item becomes an
    /// <see cref="ItemFailure"/> and the rest goes on; each finished item is saved, so a resume never does it twice.
    /// </summary>
    private async Task<JobOutcome> ContinueAfterFormatAsync(JobState state, IProgress<JobProgress>? p, CancellationToken ct)
    {
        var run = new Run(state, p);
        var stop = state.Plan.Formats ? await RestoreAsync(run, ct) : DeleteAndRename(run, ct);
        if (stop is not null) return stop;
        if (await AddNewAsync(run, ct) is { } s1) return s1;
        if (await AddPs1Async(run, ct) is { } s2) return s2;
        if (await ArtAsync(run, ct) is { } s3) return s3;

        Enter(run, JobStage.Checking, CheckingText);
        var report = Check(run);   // everything is written: a stick that cannot be read now only adds a note

        Enter(run, JobStage.Done, CheckingText);
        store.Delete();
        if (run.State.BackupId is { } id)
        {
            try
            {
                // An item from the stick that did not come back exists only in this backup: the cleanup must never offer it.
                if (run.Unrestored.Count > 0) registry.MarkUnrestored(id);
                registry.ClearJob(id);
            }
            catch (Exception e) when (IsIoError(e))
            {
                // The list of backups cannot be opened now: the backup keeps the job's mark, so the cleanup never offers it.
            }
        }
        p?.Report(new JobProgress(JobStage.Done, "", 100));
        return new JobOutcome.Finished(report);
    }

    private void Enter(Run run, JobStage stage, string text)
    {
        if (run.State.Stage < stage)
        {
            run.State = run.State with { Stage = stage };
            Save(run.State);
        }
        run.Progress?.Report(new JobProgress(stage, text, 0));
    }

    private void MarkDone(Run run, string key)
    {
        run.State = run.State with { Done = new HashSet<string>(run.State.Done, StringComparer.Ordinal) { key } };
        Save(run.State);
    }

    /// <summary>
    /// True when the stick is no longer there, or when another stick is at the same letter: the expected serial (the new
    /// one after formatting, the one read before otherwise) is known and the stick's now differs (<see cref="Run.Swapped"/>)
    /// or cannot be read (<see cref="Run.Unproven"/>): an unknown serial never counts as the same stick.
    /// </summary>
    private bool Gone(Run run)
    {
        if (!Directory.Exists(run.Root)) return true;
        var expected = run.State.Plan.Formats ? run.State.SerialAfter : run.State.SerialBefore;
        if (expected is null) return false;
        uint? now;
        try { now = ports.Volumes.Read(run.Root).Serial; }
        catch (IOException) { return true; }
        if (now == expected) return false;
        if (now is null) run.Unproven = true;
        else run.Swapped = true;
        return true;
    }

    private static JobOutcome GoneStop(Run run) =>
        run.Swapped ? Stop(string.Format(OtherStickText, run.State.Plan.Stick.Label))
        : run.Unproven ? Stop(string.Format(UnprovenStickText, run.State.Plan.Stick.Label))
        : Stop(run.State.BackupFolder is { } folder ? string.Format(StickGoneText, folder) : StickGoneAddOnlyText);

    private static IProgress<CopyProgress> CopyRelay(Run run, JobStage stage, string text) =>
        new Relay<CopyProgress>(c => run.Progress?.Report(new JobProgress(stage, text, Percent(c.BytesDone, Math.Max(1, c.BytesTotal)))));

    private static bool IsIoError(Exception e) => e is IOException or UnauthorizedAccessException;

    // ---- restore ----

    private async Task<JobOutcome?> RestoreAsync(Run run, CancellationToken ct)
    {
        Enter(run, JobStage.Restoring, string.Format(RestoringText, ""));
        if (Gone(run)) return GoneStop(run);
        var folder = run.State.BackupFolder!;
        TargetFileSystem fs;
        try
        {
            OplLayout.EnsureFolders(run.Root);
            fs = ports.Volumes.Read(run.Root).FileSystem;
        }
        catch (Exception e) when (IsIoError(e))
        {
            return Gone(run) ? GoneStop(run) : Stop(Said(e, StickNotPreparedText));
        }

        var items = run.State.BackedUp.GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.Last());
        foreach (var g in run.State.Plan.Staying.OrderByDescending(g => g.Game.SizeBytes))
        {
            if (run.Has(g.Key)) continue;   // restored before a crash or a stop
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var text = string.Format(RestoringText, g.Title);
            run.Progress?.Report(new JobProgress(JobStage.Restoring, text, 0));
            try
            {
                if (!items.TryGetValue(g.Key, out var item) || item.Kind != BackupItemKind.Game)
                    throw new BrokenRecordException("o jogo não está na lista do backup");
                await RestoreGameAsync(run, g, item, fs, CopyRelay(run, JobStage.Restoring, text), ct);
                MarkDone(run, g.Key);
            }
            catch (Exception e) when (IsRestoreError(e))
            {
                if (Gone(run)) return GoneStop(run);
                // The Jogos screen only adds ISOs: a ul game is brought back from its parts.
                var advice = g.Game.Storage == GameStorage.Ul
                    ? string.Format(UlAdviceText, folder, g.Game.Code?.Value ?? "")
                    : string.Format(IsoAdviceText, folder);
                run.FailRestore(g.Key, new ItemFailure(g.Title, RestoreFailureText(e, g.Title) + " " + advice));
            }
        }

        foreach (var item in run.State.BackedUp.Where(i => i.Kind is BackupItemKind.OplFolder or BackupItemKind.Stray))
        {
            if (run.Has(item.Key)) continue;
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var rel = item.Key[(item.Key.IndexOf(':') + 1)..];
            var text = string.Format(RestoringText, rel);
            try
            {
                // Empty folders too: the backup mirrors the tree.
                var target = UnderRoot(run.Root, rel) ?? throw new BrokenRecordException("o caminho não fica dentro do pendrive");
                var dir = Path.Combine(folder, rel);
                if (Directory.Exists(dir))
                {
                    Directory.CreateDirectory(target);
                    foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories))
                        Directory.CreateDirectory(Path.Combine(run.Root, Path.GetRelativePath(folder, sub)));
                }
                foreach (var f in item.Files)
                {
                    var dest = UnderRoot(run.Root, f.RelativePath) ?? throw new BrokenRecordException("o caminho não fica dentro do pendrive");
                    await RestoreFileAsync(Path.Combine(folder, f.RelativePath), dest, f, fs, CopyRelay(run, JobStage.Restoring, text), ct);
                }
                MarkDone(run, item.Key);
            }
            catch (Exception e) when (IsRestoreError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.FailRestore(item.Key, new ItemFailure(rel, RestoreFailureText(e, rel) + " " + string.Format(FileAdviceText, folder, rel)));
            }
        }

        // The art of the PS1 games is keyed by the launcher's name, which the import below does not know: file by file.
        foreach (var item in run.State.BackedUp.Where(i => i.Key == BackupWriter.Ps1ArtKey))
        {
            if (run.Has(item.Key)) continue;
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var text = string.Format(RestoringText, Ps1ArtName);
            try
            {
                foreach (var f in item.Files)
                {
                    var dest = UnderRoot(run.Root, f.RelativePath) ?? throw new BrokenRecordException("o caminho não fica dentro do pendrive");
                    await RestoreFileAsync(Path.Combine(folder, f.RelativePath), dest, f, fs, CopyRelay(run, JobStage.Restoring, text), ct);
                }
                MarkDone(run, item.Key);
            }
            catch (Exception e) when (IsRestoreError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.FailRestore(item.Key, new ItemFailure(Ps1ArtName, RestoreFailureText(e, Ps1ArtName) + " " + string.Format(Ps1ArtAdviceText, folder)));
            }
        }

        if (!run.Has(BackupArtKey))
        {
            if (Gone(run)) return GoneStop(run);
            try
            {
                ArtInstaller.ImportFolder(Path.Combine(folder, "ART"), run.Root, overwrite: false);
                MarkDone(run, BackupArtKey);
            }
            catch (Exception e) when (IsIoError(e))
            {
                if (Gone(run)) return GoneStop(run);
                // The art exists only in the backup now: the backup must never be offered by the cleanup.
                run.FailRestore(BackupArtKey, new ItemFailure("artes", string.Format(BackupArtFailedText, Why(e), folder)));
            }
        }
        return null;
    }

    private async Task RestoreGameAsync(Run run, PlannedGame g, BackupItem item, TargetFileSystem fs,
        IProgress<CopyProgress> progress, CancellationToken ct)
    {
        var folder = run.State.BackupFolder!;
        var root = run.Root;
        var code = item.Code ?? g.Game.Code ?? throw new BrokenRecordException("falta o código do jogo");

        if (item.Storage == GameStorage.Ul)
        {
            // The ul entry is rebuilt from the job's record (the manifest), never from the backup's own ul.cfg, which
            // is not checked; each part's checksum is checked while it is copied back.
            var source = SourceEntryOf(item, code);
            var sums = item.Files.Select(f => f.Sha256).ToList();
            var target = new UlEntry(g.FinalName, code, source.Parts, source.Media);
            if (await UlAlreadyThereAsync(root, target, names => PartsMatchAsync(names, sums, ct))) return;
            ClearHalfDoneUl(root, target);
            await UlPartsCopier.CopyAsync(folder, source, g.FinalName, root, sums, progress, ct);
            return;
        }

        if (item.Files.Count != 1) throw new BrokenRecordException("o jogo devia ter um arquivo só");
        var file = item.Files[0];
        var src = Path.Combine(folder, file.RelativePath);
        var media = item.Media ?? (g.Game.Storage == GameStorage.IsoCd ? DiscMedia.CD : DiscMedia.DVD);

        if (g.Target == GameStorage.Ul)
        {
            // An ISO that has to be split (over 4 GB on FAT32): its checksum in the backup is checked first.
            int parts = (int)Math.Max(1, (file.SizeBytes + UlSplitter.DefaultPartSize - 1) / UlSplitter.DefaultPartSize);
            var target = new UlEntry(GameFileName.ForUl(g.Title, code), code, (byte)Math.Min(parts, 255), media);
            if (await UlAlreadyThereAsync(root, target, async names =>
                    string.Equals(await Sha256Async(names, ct), file.Sha256, StringComparison.OrdinalIgnoreCase))) return;
            ClearHalfDoneUl(root, target);
            var checking = string.Format(CheckingBackupText, g.Title);
            var bad = await _writer.VerifyAsync(root, folder, [item], stickSide: false, CopyRelay(run, JobStage.Restoring, checking), ct);
            if (bad.Count > 0) throw new InvalidDataException("a ISO do backup não confere");
            await new GameCopier().CopyAsync(new DiscInfo(code, media, file.SizeBytes, true, src), g.Title, TargetOf(root, run.State.Plan.Naming),
                CopyMode.Ul, progress, ct);
            // The split has no checksum of its own: the parts, read back in order, must be the backed-up ISO.
            var written = UlCfgFile.Read(root).FirstOrDefault(e => e.Code.Value == code.Value);
            List<string> writtenParts = written is null
                ? []
                : Enumerable.Range(0, written.Parts).Select(i => Path.Combine(root, written.PartFileName(i))).ToList();
            if (written is null || !writtenParts.All(File.Exists)
                || !string.Equals(await Sha256Async(writtenParts, ct), file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                UlCfgFile.Remove(root, code);   // just written by this copy (it refuses a code already in ul.cfg)
                throw new InvalidDataException("as partes gravadas não conferem com a ISO do backup");
            }
            return;
        }

        if (!StickGameEdits.IsPlainName(g.FinalName)) throw new BrokenRecordException("o nome final do jogo é inválido");
        var dest = Path.Combine(root, g.Game.Storage == GameStorage.IsoCd ? "CD" : "DVD", g.FinalName);
        await RestoreFileAsync(src, dest, file, fs, progress, ct);
    }

    /// <summary>
    /// Copies one backed-up file back by <see cref="GameCopier.CopyIsoFileAsync"/> (its checksum checked while reading,
    /// its fragmentation warning ignored: the check at the end reports games). A leftover <c>.part</c> of a copy cut in
    /// the middle is deleted first; a file already there with the recorded checksum was finished before a crash.
    /// </summary>
    private static async Task RestoreFileAsync(string src, string dest, BackupFile f, TargetFileSystem fs,
        IProgress<CopyProgress> progress, CancellationToken ct)
    {
        DeleteIfThere(dest + ".part");
        if (File.Exists(dest) && new FileInfo(dest).Length == f.SizeBytes
            && string.Equals(await Sha256Async([dest], ct), f.Sha256, StringComparison.OrdinalIgnoreCase)) return;
        await GameCopier.CopyIsoFileAsync(src, dest, fs, f.Sha256, progress, ct);
    }

    /// <summary>The job's record of the backup lacks or contradicts what is needed to bring an item back.</summary>
    private sealed class BrokenRecordException(string reason) : Exception(reason)
    {
        public string Reason { get; } = reason;
    }

    private static bool IsRestoreError(Exception e) =>
        IsIoError(e) || e is InvalidDataException or BrokenRecordException or InvalidOperationException or ArgumentException;

    private string RestoreFailureText(Exception e, string name) => e switch
    {
        InvalidDataException => string.Format(RestoreMismatchText, name),
        BrokenRecordException broken => string.Format(RestoreBrokenRecordText, name, broken.Reason),
        _ => string.Format(RestoreFailedText, name, Why(e)),
    };

    /// <summary>A stick-relative path from the job file, refused when empty, rooted or escaping the stick.</summary>
    private static string? UnderRoot(string root, string relative) =>
        string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) ? null : StickGameEdits.Inside(root, Path.Combine(root, relative));

    /// <summary>The backed-up ul entry as it was on the stick (its name may be Latin-1, as other tools write it).</summary>
    private static UlEntry SourceEntryOf(BackupItem item, GameCode code)
    {
        var name = item.UlName ?? throw new BrokenRecordException("falta o nome do jogo em partes");
        if (name.Length > UlEntry.NameMax || name.Any(c => c > 0xFF) || item.Files.Count is < 1 or > 255)
            throw new BrokenRecordException("o nome do jogo em partes é inválido");
        var raw = new byte[UlEntry.RecordSize];
        Encoding.Latin1.GetBytes(name, 0, name.Length, raw, 0);
        Encoding.ASCII.GetBytes("ul.", 0, 3, raw, 32);
        Encoding.ASCII.GetBytes(code.Value, 0, code.Value.Length, raw, 35);
        raw[47] = (byte)item.Files.Count;
        raw[48] = (byte)(item.Media ?? DiscMedia.DVD);
        raw[53] = 0x08;
        UlEntry entry;
        try { entry = UlEntry.FromBytes(raw); }
        catch (ArgumentException) { throw new BrokenRecordException("o jogo em partes é inválido"); }
        for (int i = 0; i < entry.Parts; i++)
        {
            if (!string.Equals(entry.PartFileName(i), Path.GetFileName(item.Files[i].RelativePath), StringComparison.OrdinalIgnoreCase))
                throw new BrokenRecordException("os arquivos das partes não batem com a lista");
        }
        return entry;
    }

    /// <summary>True when ul.cfg already has <paramref name="target"/> (same name and parts) and its parts hold the backed-up bytes.</summary>
    private static async Task<bool> UlAlreadyThereAsync(string root, UlEntry target, Func<IReadOnlyList<string>, Task<bool>> sameBytes)
    {
        var e = UlCfgFile.Read(root).FirstOrDefault(x => x.Code.Value == target.Code.Value);
        if (e is null || e.Name != target.Name) return false;
        var paths = Enumerable.Range(0, e.Parts).Select(i => Path.Combine(root, e.PartFileName(i))).ToList();
        return paths.All(File.Exists) && await sameBytes(paths);
    }

    private static async Task<bool> PartsMatchAsync(IReadOnlyList<string> paths, IReadOnlyList<string> sums, CancellationToken ct)
    {
        if (paths.Count != sums.Count) return false;
        for (int i = 0; i < paths.Count; i++)
        {
            if (!string.Equals(await Sha256Async([paths[i]], ct), sums[i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>
    /// What a copy cut in the middle leaves of this game: <c>.part</c> files, and parts already renamed but without a
    /// ul.cfg record. Only used after formatting, when everything on the stick was written by this job.
    /// </summary>
    private static void ClearHalfDoneUl(string root, UlEntry target)
    {
        for (int i = 0; i < target.Parts; i++) DeleteIfThere(Path.Combine(root, target.PartFileName(i)) + ".part");
        foreach (var orphan in UlCfgFile.FindOrphanParts(root, target.Code)) File.Delete(orphan);
    }

    private static void DeleteIfThere(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static Task<string> Sha256Async(IReadOnlyList<string> paths, CancellationToken ct) => Task.Run(() =>
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1024 * 1024];
        foreach (var path in paths)
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan);
            int got;
            while ((got = s.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, got);
            }
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }, ct);

    // ---- "Somente adicionar": delete and rename, only what the plan lists ----

    private JobOutcome? DeleteAndRename(Run run, CancellationToken ct)
    {
        var plan = run.State.Plan;
        Enter(run, JobStage.Deleting, string.Format(DeletingText, ""));
        // The copy of a repeated game that was not chosen.
        foreach (var g in plan.Leaving)
        {
            var key = "apagar:" + StickExam.KeyOf(g);
            if (run.Has(key)) continue;
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var name = g.Storage == GameStorage.Ul ? g.Title : Path.GetFileName(g.Path);
            string? isoPath = null;
            if (g.Storage != GameStorage.Ul && (isoPath = StickGameEdits.Inside(run.Root, OnStick(g, plan.Stick.Root, run.Root).Path)) is null)
            {
                run.Failures.Add(new ItemFailure(name, string.Format(OutsideStickText, name)));
                continue;
            }
            run.Progress?.Report(new JobProgress(JobStage.Deleting, string.Format(DeletingText, name), 0));
            try
            {
                if (Gone(run)) return GoneStop(run);   // right before deleting: never on another stick
                if (g.Storage == GameStorage.Ul)
                {
                    if (g.Code is { } code) UlCfgFile.Remove(run.Root, code);
                }
                else DeleteIfThere(isoPath!);
                MarkDone(run, key);
            }
            catch (Exception e) when (IsIoError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(name, string.Format(DeleteFailedText, name, Why(e))));
            }
        }
        // Stray files and folders the technician marked.
        foreach (var x in plan.DeletedStrays)
        {
            var key = "apagar:" + x.RelativePath;
            if (run.Has(key)) continue;
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var path = UnderRoot(run.Root, x.RelativePath);
            if (path is null)
            {
                var shown = string.IsNullOrWhiteSpace(x.RelativePath) ? "Um item sem nome" : x.RelativePath;
                run.Failures.Add(new ItemFailure(shown, string.Format(OutsideStickText, shown)));
                continue;
            }
            run.Progress?.Report(new JobProgress(JobStage.Deleting, string.Format(DeletingText, x.RelativePath), 0));
            try
            {
                if (Gone(run)) return GoneStop(run);   // right before deleting: never on another stick
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else DeleteIfThere(path);
                MarkDone(run, key);
            }
            catch (Exception e) when (IsIoError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(x.RelativePath, string.Format(DeleteFailedText, x.RelativePath, Why(e))));
            }
        }

        Enter(run, JobStage.Renaming, string.Format(RenamingText, ""));
        foreach (var g in plan.Staying.Where(g => g.Renamed))
        {
            var key = "renomear:" + g.Key;
            if (run.Has(key)) continue;
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            run.Progress?.Report(new JobProgress(JobStage.Renaming, string.Format(RenamingText, g.Title), 0));
            try
            {
                if (g.Game.Storage == GameStorage.Ul)
                    UlCfgFile.Rename(run.Root, g.Game.Code!.Value, g.FinalName);   // finishes an interrupted rename too
                else
                {
                    var path = StickGameEdits.Inside(run.Root, OnStick(g.Game, plan.Stick.Root, run.Root).Path);
                    if (path is null || !StickGameEdits.IsPlainName(g.FinalName))
                    {
                        run.Failures.Add(new ItemFailure(g.Title, string.Format(OutsideStickText, g.Title)));
                        continue;
                    }
                    StickGameEdits.RenameIso(path, g.FinalName);
                }
                MarkDone(run, key);
            }
            catch (Exception e) when (IsIoError(e) || e is InvalidOperationException or ArgumentException)
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(g.Title, string.Format(RenameFailedText, g.Title, Why(e))));
            }
        }
        return null;
    }

    // ---- new games ----

    private async Task<JobOutcome?> AddNewAsync(Run run, CancellationToken ct)
    {
        Enter(run, JobStage.AddingNew, string.Format(AddingText, ""));
        if (Gone(run)) return GoneStop(run);
        var todo = run.State.Plan.Entering.Where(g => !run.Has(NewKey(g))).ToList();
        var present = new List<LibraryGame>();
        foreach (var g in todo)
        {
            if (File.Exists(g.Path)) present.Add(g);
            else run.Failures.Add(new ItemFailure(g.Name, string.Format(NotInLibraryText, g.Name)));
        }
        if (present.Count == 0) return null;

        // Prepared only now, after the restore: the checks see the stick as it is.
        IReadOnlyList<PendingGame> prepared;
        try
        {
            prepared = await ports.Games.PrepareAsync(present.Select(g => g.Path).ToList(), TargetOf(run.Root, run.State.Plan.Naming), run.State.Plan.EnteringTitles, ct);
        }
        catch (Exception e) when (IsIoError(e) || e is InvalidOperationException)
        {
            if (Gone(run)) return GoneStop(run);
            foreach (var g in present) run.Failures.Add(new ItemFailure(g.Name, string.Format(AddFailedText, g.Name, Why(e))));
            return null;
        }

        foreach (var g in present)
        {
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var text = string.Format(AddingText, g.Name);
            run.Progress?.Report(new JobProgress(JobStage.AddingNew, text, 0));
            var pending = prepared.FirstOrDefault(x => SamePath(x.IsoPath, g.Path));
            if (pending is null)
            {
                run.Failures.Add(new ItemFailure(g.Name, string.Format(NotInLibraryText, g.Name)));
                continue;
            }
            if (pending.Problem is { } problem)
            {
                run.Failures.Add(new ItemFailure(g.Name, problem));
                continue;
            }
            try
            {
                var target = TargetOf(run.Root, run.State.Plan.Naming);
                if (Collides(pending, target) && AlreadyAdded(pending, target, g.Path))
                {
                    // Copied before a crash that came before the save of "done": the game is there, whole.
                    MarkDone(run, NewKey(g));
                    continue;
                }
                if (Collides(pending, target))
                {
                    // Ruling F11: the same code as a game on the stick (ul.cfg has one record per code) or the same name.
                    run.Failures.Add(new ItemFailure(g.Name, string.Format(SameCodeText, g.Name, pending.Disc!.Code.Value)));
                    continue;
                }
                await ports.Games.AddAsync(pending, target, CopyRelay(run, JobStage.AddingNew, text), ct);
                MarkDone(run, NewKey(g));
            }
            catch (Exception e) when (IsIoError(e) || e is InvalidOperationException or ArgumentException)
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(g.Name, string.Format(AddFailedText, g.Name, Why(e))));
            }
        }
        return null;
    }

    private static string NewKey(LibraryGame g) => "novo:" + g.Path;

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when what collides is this very game, finished: same size as the library file (the ISO with its final name,
    /// or the ul parts of that code together).
    /// </summary>
    private static bool AlreadyAdded(PendingGame g, DriveTarget target, string libraryPath)
    {
        if (g.Disc is not { } disc) return false;
        long size = new FileInfo(libraryPath).Length;
        if (g.Mode != CopyMode.Ul)
        {
            var dest = target.IsoPath(disc, g.Title);
            return File.Exists(dest) && new FileInfo(dest).Length == size;
        }
        var entry = UlCfgFile.Read(target.Root).FirstOrDefault(e => e.Code.Value == disc.Code.Value);
        if (entry is null) return false;
        var parts = Enumerable.Range(0, entry.Parts).Select(i => Path.Combine(target.Root, entry.PartFileName(i))).ToList();
        return parts.All(File.Exists) && parts.Sum(p => new FileInfo(p).Length) == size;
    }

    private static bool Collides(PendingGame g, DriveTarget target)
    {
        if (g.Disc is not { } disc) return false;
        return g.Mode == CopyMode.Ul
            ? UlCfgFile.Contains(target.Root, disc.Code)
            : File.Exists(target.IsoPath(disc, g.Title));
    }

    // ---- PS1 games ----

    internal const string Ps1AssetsFailedSuffix = " Os jogos de PS2 já foram gravados.";
    internal const string Ps1AssetsRetrySuffix = " Depois, faça de novo com \"Somente adicionar\".";
    internal const string Ps1AssetsLocalText = "Não consegui guardar os arquivos de PS1 neste computador: {0}. Confira se há espaço no disco do computador.";
    internal const string Ps1NotInLibraryText = "Não achei {0} no acervo. Conecte a unidade do acervo e faça de novo com \"Somente adicionar\".";
    internal const string Ps1WriteFailedText = "Não consegui gravar {0}: {1}. Confira o pendrive e faça de novo com \"Somente adicionar\".";
    internal const string Ps1BadGameText = "Não consegui gravar {0}. {1}";
    internal const string Ps1UnsupportedText = "Esta versão do PS2 Kit não grava jogos de PS1. Atualize o programa e faça de novo com \"Somente adicionar\".";
    internal const string Ps1ArtFailedText = "Não consegui gravar as artes de {0}: {1}. O jogo abre normalmente sem elas.";
    internal const string Ps1ArtTypesFailedText = "Não consegui gravar estas artes de {0}: {1}. O jogo abre normalmente sem elas.";
    /// <summary>The ending of a PS1 game's name in <see cref="JobReport.Fragmented"/> (the screen gives it its own advice).</summary>
    public const string Ps1FragmentedSuffix = " (PS1)";

    private const string Ps1Text = "Convertendo {0} para o PS2…";
    private const string Ps1AllText = "os jogos de PS1";

    /// <summary>
    /// The PS1 games, after the PS2 ones: the PS1 files are downloaded (only when there is a game to write), the
    /// shared files written once, then each game. A failed download fails only the PS1 games; a game that cannot be
    /// written becomes an <see cref="ItemFailure"/> and the rest goes on. A VCD in more than one piece is a warning.
    /// </summary>
    private async Task<JobOutcome?> AddPs1Async(Run run, CancellationToken ct)
    {
        var todo = run.State.Plan.EnteringPs1.Where(g => !run.Has(Ps1Key(g))).ToList();
        if (todo.Count == 0) return null;   // no PS1 game (or all written before a crash): no stage, no download
        Enter(run, JobStage.AddingPs1, string.Format(Ps1Text, Ps1AllText));
        if (Gone(run)) return GoneStop(run);

        var present = new List<Ps1Game>();
        foreach (var g in todo)
        {
            if (g.Discs.Count > 0 && g.Discs.All(d => File.Exists(d.Path))) present.Add(g);
            else run.Failures.Add(new ItemFailure(g.Name, string.Format(Ps1NotInLibraryText, g.Name)));
        }
        if (present.Count == 0) return null;
        if (ports.Ps1 is not { } ps1)
        {
            foreach (var g in present) run.Failures.Add(new ItemFailure(g.Name, Ps1UnsupportedText));
            return null;
        }

        Ps1AssetSet assets;
        try
        {
            assets = await ps1.EnsureAssetsAsync(ct);
        }
        catch (Exception e) when (e is Ps1AssetException or InvalidOperationException || IsIoError(e))
        {
            // Download, checksum, the program's own list of files or this computer's folder: only PS1 fails.
            var why = IsIoError(e) ? string.Format(Ps1AssetsLocalText, Why(e)) : Said(e);
            var ps2Written = run.State.Plan.Entering.Any(g => run.Has(NewKey(g)));   // "already written" only when true
            var text = why + (ps2Written ? Ps1AssetsFailedSuffix : "") + Ps1AssetsRetrySuffix;
            foreach (var g in present) run.Failures.Add(new ItemFailure(g.Name, text));
            return null;
        }
        try
        {
            await ps1.WriteSharedAsync(run.Root, assets, run.State.Plan.Ps1ExFat, ct);
        }
        catch (Exception e) when (IsIoError(e))
        {
            if (Gone(run)) return GoneStop(run);
            foreach (var g in present) run.Failures.Add(new ItemFailure(g.Name, string.Format(Ps1WriteFailedText, g.Name, Why(e))));
            return null;
        }

        foreach (var g in present)
        {
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var text = string.Format(Ps1Text, g.OplTitle);
            run.Progress?.Report(new JobProgress(JobStage.AddingPs1, text, 0));
            try
            {
                var written = await ps1.InstallAsync(g, run.Root, assets, CopyRelay(run, JobStage.AddingPs1, text), ct);
                if (written.Code is { } code) run.Ps1Codes[g.Key] = code;
                if (written.Fragmented) run.Ps1Fragmented.Add(g.OplTitle + Ps1FragmentedSuffix);
                MarkDone(run, Ps1Key(g));
            }
            catch (Exception e) when (IsIoError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(g.Name, string.Format(Ps1WriteFailedText, g.Name, Why(e))));
            }
            catch (Exception e) when (e is Ps1FormatException or InvalidOperationException)
            {
                // The game itself cannot be converted; the message already says what to do.
                run.Failures.Add(new ItemFailure(g.Name, string.Format(Ps1BadGameText, g.Name, Said(e))));
            }
        }
        return null;
    }

    private static string Ps1Key(Ps1Game g) => "ps1:" + g.Key;

    // ---- art ----

    private async Task<JobOutcome?> ArtAsync(Run run, CancellationToken ct)
    {
        var plan = run.State.Plan;
        Enter(run, JobStage.Art, string.Format(ArtText, ""));
        if (Gone(run)) return GoneStop(run);

        // Ruling F6: ManualArt is keyed by game key; the staying games (and the entering ones) give the code.
        var games = new Dictionary<string, (GameCode Code, string Name)>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in plan.Staying)
            if (g.Game.Code is { } c && !run.Unrestored.Contains(g.Key)) games[g.Key] = (c, g.Title);   // no art for a game that is not back
        foreach (var g in plan.Entering)
            if (g.Code is { } c && run.Has(NewKey(g))) games[g.Path] = (c, g.Name);

        foreach (var (key, art) in plan.ManualArt.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var doneKey = "arte:" + key;
            if (run.Has(doneKey) || !games.TryGetValue(key, out var game)) continue;
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            run.Progress?.Report(new JobProgress(JobStage.Art, string.Format(ArtText, game.Name), 0));
            try
            {
                var notWritten = await ports.Art.ApplyAsync(game.Code, run.Root, art, ct);
                if (notWritten.Count > 0) run.Failures.Add(new ItemFailure(game.Name, ArtTypesFailure(game.Name, notWritten)));
                MarkDone(run, doneKey);
            }
            catch (Exception e) when (IsArtError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(game.Name, string.Format(ArtFailedText, game.Name, Why(e))));
            }
        }

        var names = plan.Staying.Where(g => g.Game.Code is not null)
            .GroupBy(g => g.Game.Code!.Value.Value).ToDictionary(x => x.Key, x => x.First().Title);
        var back = plan.Staying.Where(g => g.Game.Code is not null && !run.Unrestored.Contains(g.Key))
            .Select(g => g.Game.Code!.Value.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var value in plan.ArtToFill)
        {
            var doneKey = "artes:" + value;
            if (run.Has(doneKey) || !GameCode.TryParse(value, out var code)) continue;
            if (plan.Formats && !back.Contains(code.Value)) continue;   // the game did not come back: no art for it
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            var name = names.TryGetValue(code.Value, out var t) ? t : code.Value;
            run.Progress?.Report(new JobProgress(JobStage.Art, string.Format(ArtText, name), 0));
            try
            {
                var missing = MissingArt(run.Root, code);   // what is missing now, after the backup's and the chosen art
                if (missing.Count > 0)
                {
                    // A type the source does not have is no failure; one that could not be fetched or written is.
                    var result = await ports.Art.FillMissingAsync(code, run.Root, missing, ct);
                    if (result.Failed.Count > 0) run.Failures.Add(new ItemFailure(name, ArtTypesFailure(name, result.Failed)));
                }
                MarkDone(run, doneKey);
            }
            catch (Exception e) when (IsArtError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(name, string.Format(ArtFailedText, name, Why(e))));
            }
        }

        // PS1 art is keyed by the launcher name (ART\XX.<name>.ELF_COV.png), every type by the automatic pick.
        foreach (var g in plan.EnteringPs1)
        {
            var doneKey = "ps1arte:" + g.Key;
            if (run.Has(doneKey) || !run.Has(Ps1Key(g)) || ports.Ps1 is not { } ps1) continue;
            GameCode? found = run.Ps1Codes.TryGetValue(g.Key, out var read) ? read : g.Code;
            if (found is not { } code)
            {
                run.Ps1ArtMissing.Add(g.OplTitle);   // no code: no art source to ask, so no cover
                continue;
            }
            if (Gone(run)) return GoneStop(run);
            ct.ThrowIfCancellationRequested();
            run.Progress?.Report(new JobProgress(JobStage.Art, string.Format(ArtText, g.Name), 0));
            try
            {
                var result = await ps1.FillArtAsync(code, Ps1Names.ElfName(g), run.Root, ct);
                if (result.Failed.Count > 0)
                    run.Failures.Add(new ItemFailure(g.Name, string.Format(Ps1ArtTypesFailedText, g.Name, ArtNames(result.Failed))));
                if (!result.Installed.Contains(ArtType.COV)) run.Ps1ArtMissing.Add(g.OplTitle);
                MarkDone(run, doneKey);
            }
            catch (Exception e) when (IsArtError(e))
            {
                if (Gone(run)) return GoneStop(run);
                run.Failures.Add(new ItemFailure(g.Name, string.Format(Ps1ArtFailedText, g.Name, Why(e))));
                run.Ps1ArtMissing.Add(g.OplTitle);
            }
        }
        return null;
    }

    private static string ArtTypesFailure(string game, IEnumerable<ArtType> types) =>
        string.Format(ArtTypesFailedText, game, ArtNames(types));

    private static string ArtNames(IEnumerable<ArtType> types) => string.Join(", ", types.Distinct().Order().Select(ArtName));

    /// <summary>The pt-BR name of an art type, as the art picker shows it.</summary>
    internal static string ArtName(ArtType t) => t switch
    {
        ArtType.COV => "frente",
        ArtType.COV2 => "verso",
        ArtType.LAB => "lombada",
        ArtType.ICO => "ícone",
        ArtType.LGO => "logo",
        ArtType.SCR => "tela 1",
        ArtType.SCR2 => "tela 2",
        ArtType.BG => "fundo",
        _ => t.ToString(),
    };

    private static bool IsArtError(Exception e) =>
        IsIoError(e) || e is InvalidOperationException or ArgumentException or HttpRequestException;

    private static HashSet<ArtType> MissingArt(string root, GameCode code)
    {
        var present = new HashSet<ArtType>();
        var dir = Path.Combine(root, "ART");
        if (Directory.Exists(dir))
        {
            var pattern = new Regex("^" + Regex.Escape(code.Value) + @"_(?<type>[A-Z0-9]+)\.(png|jpg)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var m = pattern.Match(Path.GetFileName(f));
                if (m.Success && Enum.TryParse<ArtType>(m.Groups["type"].Value, true, out var t)) present.Add(t);
            }
        }
        return Enum.GetValues<ArtType>().Where(t => !present.Contains(t)).ToHashSet();
    }

    // ---- result ----

    /// <summary>Reads the stick again: games, the ones in more pieces than the OPL likes, and the ones without a cover.</summary>
    private JobReport Check(Run run)
    {
        JobReport report;
        if (Gone(run))
            report = Unchecked(run, run.Swapped ? "o pendrive foi trocado por outro"
                : run.Unproven ? "não deu para confirmar que é o mesmo pendrive" : "o pendrive foi desconectado");
        else
        {
            try
            {
                report = CheckStick(run);
            }
            catch (Exception e) when (IsIoError(e) || e is InvalidOperationException)
            {
                report = Unchecked(run, Why(e));
            }
        }
        return WithPs1(run, report);
    }

    /// <summary>The PS1 games written (in this run or before a crash), the VCDs in more than one piece and the ones without a cover.</summary>
    private static JobReport WithPs1(Run run, JobReport report)
    {
        var plan = run.State.Plan;
        var added = plan.EnteringPs1.Where(g => run.Has(Ps1Key(g))).Select(g => g.OplTitle).ToList();
        return report with
        {
            Fragmented = [.. report.Fragmented, .. run.Ps1Fragmented],
            ArtMissing = [.. report.ArtMissing, .. run.Ps1ArtMissing.Distinct()],
            Ps1Added = added,
            Ps1NeedsMemoryCardCopy = plan.Ps1ExFat && added.Count > 0,
        };
    }

    /// <summary>The work is done but the stick could not be read again: the result says so instead of failing.</summary>
    private static JobReport Unchecked(Run run, string why) =>
        new([], [], [.. run.Failures, new ItemFailure("pendrive", string.Format(UncheckedText, why))], [], run.State.BackupFolder);

    private JobReport CheckStick(Run run)
    {
        var root = run.Root;
        var fs = ports.Volumes.Read(root).FileSystem;   // throws IOException when the stick is gone
        var scan = DriveScanner.ScanWithCleanup(root);
        int limit = fs switch
        {
            TargetFileSystem.Fat32 => 1,
            TargetFileSystem.ExFat => ClientPlanner.NewOplMaxExtents,
            _ => int.MaxValue,
        };
        IReadOnlyList<UlEntry> ul;
        try { ul = UlCfgFile.Read(root); }
        catch (Exception e) when (IsIoError(e)) { ul = []; }

        var fragmented = new List<string>();
        if (limit != int.MaxValue)
        {
            foreach (var g in scan.Games)
            {
                int n = 0;
                if (g.Storage == GameStorage.Ul)
                {
                    foreach (var e in ul.Where(e => g.Code is { } c && e.Code.Value == c.Value))
                        for (int i = 0; i < e.Parts; i++) n = Math.Max(n, Extents(Path.Combine(root, e.PartFileName(i))));
                }
                else n = Extents(g.Path);
                if (n > limit && !fragmented.Contains(g.Title)) fragmented.Add(g.Title);
            }
        }
        var artMissing = scan.Games
            .Where(g => g.Code is not null && !g.ArtTypesPresent.Contains(nameof(ArtType.COV), StringComparer.OrdinalIgnoreCase))
            .Select(g => g.Title).Distinct().ToList();
        if (!Directory.Exists(root)) throw new IOException("o pendrive foi desconectado");   // the scan above saw a vanishing stick
        return new JobReport(scan.Games, fragmented, run.Failures.ToList(), artMissing, run.State.BackupFolder);
    }

    private int Extents(string path)
    {
        try { return Math.Max(0, ports.CountExtents(path)); }
        catch (Exception e) when (IsIoError(e) || e is InvalidOperationException) { return 0; }   // unknown
    }

    /// <summary>The drive the restore writes to, with the file system the volume reader says (never <c>DriveTarget.FromRoot</c>, ruling F8).</summary>
    internal DriveTarget TargetOf(string root, IsoNaming naming)
    {
        var facts = ports.Volumes.Read(root);
        return new DriveTarget(root, facts.FileSystem, facts.FreeBytes) { Naming = naming };
    }

    // ---- helpers ----

    /// <summary>Manifest with our Id and every backed-up file there with its size; null when it is fine.</summary>
    private static string? CheckBackupKept(JobState s)
    {
        var folder = s.BackupFolder;
        if (folder is null || !Directory.Exists(folder)) return string.Format(BackupMissingText, folder);
        var m = BackupWriter.ReadManifest(folder);
        if (m is null || m.Id != s.BackupId) return string.Format(BackupBrokenText, folder);
        foreach (var f in s.BackedUp.SelectMany(i => i.Files))
        {
            var path = Path.Combine(folder, f.RelativePath);
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length != f.SizeBytes) return string.Format(BackupBrokenText, folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return string.Format(BackupBrokenText, folder);
            }
        }
        return null;
    }

    private JobOutcome Waiting(JobState s, string what, PS2Kit.Core.Formatting.DiskFailure? failure = null) =>
        new JobOutcome.WaitingForFormat(what + " " + string.Format(FormatAgainText, s.BackupFolder)) { Failure = failure };

    private static void DeleteLeftovers(string folder)
    {
        foreach (var f in Directory.EnumerateFiles(folder, "*.ps2kit.part", SearchOption.AllDirectories).ToList())
        {
            try { File.Delete(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the next copy overwrites it */ }
        }
    }

    private JobState OnRoot(JobState s, string root)
    {
        if (string.Equals(Path.GetFullPath(s.StickRoot), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) return s;
        var moved = s with { StickRoot = root };
        Save(moved);
        return moved;
    }

    /// <summary>The game as it is now on <paramref name="root"/> (the drive letter may differ from the reading).</summary>
    private static InstalledGame OnStick(InstalledGame g, string readRoot, string root)
    {
        if (string.Equals(Path.GetFullPath(readRoot), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) return g;
        return g with { Path = Path.Combine(root, Path.GetRelativePath(readRoot, g.Path)) };
    }

    /// <summary>Null only when the stick at <paramref name="root"/> has a known serial equal to the known <see cref="JobState.SerialBefore"/>.</summary>
    private string? WhyNotSameStick(JobState s, string root)
    {
        uint? serial;
        try { serial = ports.Volumes.Read(root).Serial; }
        catch (IOException e) { return Said(e, StickUnreadableText); }
        if (serial is null || s.SerialBefore is null) return string.Format(UnprovenStickText, s.Plan.Stick.Label);
        return serial != s.SerialBefore ? string.Format(OtherStickText, s.Plan.Stick.Label) : null;
    }

    private static HashSet<string> NothingDone() => new(StringComparer.Ordinal);

    private static bool Has(JobState s, string key) => s.BackedUp.Any(i => i.Key == key);

    private static IProgress<CopyProgress>? VerifyProgress(IProgress<JobProgress>? p) =>
        p is null ? null : new Relay<CopyProgress>(c =>
            p.Report(new JobProgress(JobStage.BackingUp, VerifyingText, Percent(c.BytesDone, Math.Max(1, c.BytesTotal)))));

    private static double Percent(long done, long total) => Math.Clamp(done * 100.0 / total, 0, 100);

    private void Save(JobState s)
    {
        store.Save(s);
        AfterSave?.Invoke(s);
    }

    private static JobOutcome Stop(string message) => new JobOutcome.Stopped(message);

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static string Clean(string message) => message.Trim().TrimEnd('.');

    /// <summary>
    /// The reason of a failure, to go after "Não consegui …: ": the message when it is ours (pt-BR), otherwise a fixed
    /// reason by kind of error, with the technical text handed to <see cref="ClientPorts.OnHiddenError"/> instead of the
    /// screen (B-03).
    /// </summary>
    private string Why(Exception e)
    {
        if (IoReason.OwnText(e) is { } own)
        {
            // Our own wrapper of a Windows error (reading the stick for the backup): the Windows text still goes to the record.
            if (e.InnerException is { } inner && IoReason.OwnText(inner) is null) Hidden(inner);
            return Clean(own);
        }
        Hidden(e);
        return IoReason.Of(e);
    }

    /// <summary>A whole sentence: the message when it is ours; otherwise <paramref name="format"/> around the fixed reason, or a fixed sentence.</summary>
    private string Said(Exception e, string? format = null)
    {
        if (IoReason.OwnText(e) is { } own) return own;
        if (format is not null) return string.Format(format, Why(e));
        Hidden(e);
        return IoReason.Unexpected;
    }

    private void Hidden(Exception e)
    {
        try { ports.OnHiddenError?.Invoke(e); }
        catch (Exception) { /* the record is a courtesy: it never stops the job */ }
    }

    /// <summary>Reports on the caller's thread (no synchronization context hop, unlike <see cref="Progress{T}"/>).</summary>
    private sealed class Relay<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
