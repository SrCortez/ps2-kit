using PS2Kit.App.Services;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;

namespace PS2Kit.App.ViewModels;

/// <summary>One line of a block: the text on the left, the size on the right, a note in grey, and (optionally) a list that opens under it.</summary>
public sealed record ReviewLine(string Text, string? Size, string? Note)
{
    /// <summary>Lines that open under this one (for example "nome de hoje → nome novo"); null when there are none.</summary>
    public IReadOnlyList<ReviewLine>? Details { get; init; }
}

/// <summary>A labelled block of "Conferir e fazer": title in capitals, the count and size on the same line, then the lines.</summary>
public sealed record ReviewBlock(string Title, string Summary, IReadOnlyList<ReviewLine> Lines, bool StartsCollapsed)
{
    /// <summary>The block shows the space bar of the Escolher step instead of lines.</summary>
    public bool ShowsSpaceBar { get; init; }

    public bool StartsExpanded => !StartsCollapsed;
}

/// <summary>Builds the blocks of "Conferir e fazer" from the plan. Pure: no screen, no disk.</summary>
public static class ReviewBlocks
{
    /// <summary>A block with more staying games than this starts collapsed.</summary>
    public const int CollapseAbove = 5;

    /// <param name="stickName">The stick as the technician reads it, for example "G:".</param>
    /// <param name="fillArt">"Pôr artes" is on: the missing art is part of the job.</param>
    /// <param name="examFolders">All the OPL folders the exam found; the ones the plan does not keep are listed in SAI ("Manter alguns").</param>
    /// <param name="rootFiles">The loose <c>.elf</c> and <c>.cfg</c> files of the root: the formatting erases them, so SAI lists them ("Manter alguns").</param>
    public static IReadOnlyList<ReviewBlock> From(ClientPlan plan, string stickName, bool fillArt, IReadOnlyList<OplFolder>? examFolders = null,
        IReadOnlyList<StrayEntry>? rootFiles = null)
    {
        var blocks = new List<ReviewBlock>();
        if (Attention(plan) is { } attention) blocks.Add(attention);
        if (Entering(plan) is { } entering) blocks.Add(entering);
        if (Leaving(plan, examFolders, rootFiles) is { } leaving) blocks.Add(leaving);
        if (Staying(plan) is { } staying) blocks.Add(staying);
        blocks.Add(new ReviewBlock(Strings.Client_ReviewBlockSpace, "", [], false) { ShowsSpaceBar = true });
        blocks.Add(NameFormat(plan));
        if (Todo(plan, stickName, fillArt) is { } todo) blocks.Add(todo);
        return blocks;
    }

    private static string Summary(int count, long bytes) => string.Format(Format.PtBr, Strings.Client_ReviewSummary, Format.Games(count), Format.Size(bytes));

    private static ReviewBlock? Attention(ClientPlan plan) =>
        plan.Warnings.Count == 0 ? null
            : new ReviewBlock(Strings.Client_ReviewBlockAttention, "", plan.Warnings.Select(w => new ReviewLine(w, null, null)).ToList(), false);

    private static ReviewBlock? Entering(ClientPlan plan)
    {
        var count = plan.Entering.Count + plan.EnteringPs1.Count;
        if (count == 0) return null;
        var lines = plan.Entering.Select((g, i) =>
            new ReviewLine("+ " + (i < plan.EnteringNames.Count ? plan.EnteringNames[i].FinalName : g.Name), Format.Size(g.SizeBytes), null)).ToList();
        lines.AddRange(plan.EnteringPs1.Select(g => new ReviewLine("+ " + g.Name, Format.Size(g.SizeBytes), Strings.Client_PlatformPs1)));
        var bytes = plan.Entering.Sum(g => g.SizeBytes) + plan.EnteringPs1.Sum(g => g.SizeBytes);
        return new ReviewBlock(Strings.Client_ReviewBlockEntering, Summary(count, bytes), lines, false);
    }

    private static ReviewBlock? Leaving(ClientPlan plan, IReadOnlyList<OplFolder>? examFolders, IReadOnlyList<StrayEntry>? rootFiles)
    {
        var lines = new List<ReviewLine>();
        var gameNote = plan.Formats ? Strings.Client_ReviewNoteFormatting : Strings.Client_ReviewNoteDuplicate;
        lines.AddRange(plan.Leaving.Select(g => new ReviewLine("− " + g.Title, Format.Size(g.SizeBytes), gameNote)));
        // OPL folders the plan does not keep go with the formatting ("Manter alguns" only).
        var kept = plan.KeptFolders.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var goneFolders = plan.Formats ? (examFolders ?? []).Where(f => !kept.Contains(f.Name)).ToList() : [];
        lines.AddRange(goneFolders.Select(f => new ReviewLine("− " + string.Format(Format.PtBr, Strings.Client_ReviewFolder, f.Name), Format.Size(f.SizeBytes), Strings.Client_ReviewNoteFormatting)));
        var strayNote = plan.Formats ? Strings.Client_ReviewNoteFormatting : Strings.Client_ReviewNoteMarked;
        lines.AddRange(plan.DeletedStrays.Select(s => new ReviewLine("− " + s.RelativePath, Format.Size(s.SizeBytes), strayNote)));
        // Loose .elf and .cfg files of the root are erased by the formatting too; the list of apps stays when APPS stays.
        var goneRootFiles = plan.Formats
            ? (rootFiles ?? []).Where(f => !(kept.Contains("APPS") && string.Equals(f.RelativePath, StickExam.AppsListFile, StringComparison.OrdinalIgnoreCase))).ToList()
            : [];
        lines.AddRange(goneRootFiles.Select(f => new ReviewLine("− " + f.RelativePath, Format.Size(f.SizeBytes), Strings.Client_ReviewNoteFormatting)));
        if (lines.Count == 0) return null;
        long bytes = plan.Leaving.Sum(g => g.SizeBytes) + goneFolders.Sum(f => f.SizeBytes) + plan.DeletedStrays.Sum(s => s.SizeBytes)
            + goneRootFiles.Sum(f => f.SizeBytes);
        var summary = plan.DeletedStrays.Count == 0 && goneFolders.Count == 0 && goneRootFiles.Count == 0
            ? Summary(plan.Leaving.Count, bytes)
            : string.Format(Format.PtBr, Strings.Client_ReviewSummary, string.Format(Format.PtBr, Strings.Client_ReviewItems, lines.Count), Format.Size(bytes));
        return new ReviewBlock(Strings.Client_ReviewBlockLeaving, summary, lines, false);
    }

    private static ReviewBlock? Staying(ClientPlan plan)
    {
        if (plan.Staying.Count == 0 && plan.KeptFolders.Count == 0) return null;
        var lines = new List<ReviewLine>();
        var renamed = plan.Staying.Where(p => p.Renamed).ToList();
        if (renamed.Count > 0)
        {
            var details = renamed.Select(p => new ReviewLine(
                string.Format(Format.PtBr, Strings.Client_ReviewRenameItem, p.Game.Storage == GameStorage.Ul ? p.Game.Title : Path.GetFileName(p.Game.Path), p.FinalName), null, null)).ToList();
            lines.Add(new ReviewLine(renamed.Count == 1 ? Strings.Client_ReviewRenamesOne : string.Format(Format.PtBr, Strings.Client_ReviewRenamesMany, renamed.Count), null, null) { Details = details });
        }
        int ul = plan.Staying.Count(p => p.Target == GameStorage.Ul);
        if (ul > 0)
            lines.Add(new ReviewLine(ul == 1 ? Strings.Client_ReviewUlOne : string.Format(Format.PtBr, Strings.Client_ReviewUlMany, ul), null, null));
        lines.AddRange(plan.Staying.Select(p => new ReviewLine(p.Title, Format.Size(p.Game.SizeBytes), null)));
        lines.AddRange(plan.KeptFolders.Select(f => new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewFolder, f.Name), Format.Size(f.SizeBytes), null)));
        return new ReviewBlock(Strings.Client_ReviewBlockStaying, Summary(plan.Staying.Count, plan.Staying.Sum(p => p.Game.SizeBytes)), lines, plan.Staying.Count > CollapseAbove);
    }

    private static string FileSystemOf(ClientPlan plan) => plan.Formats && plan.Profile is { } profile
        ? profile == ProfileId.Ps2ExFat ? "exFAT" : "FAT32"
        : DriveChoice.FileSystemName(plan.Stick.FileSystem);

    private static ReviewBlock NameFormat(ClientPlan plan)
    {
        bool isNew = plan.Naming == IsoNaming.New;
        var fs = FileSystemOf(plan);
        var summary = string.Format(Format.PtBr, isNew ? Strings.Client_ReviewNamingNew : Strings.Client_ReviewNamingOld, fs);
        var lines = new List<ReviewLine>();
        var example = plan.EnteringNames.FirstOrDefault()?.FinalName
            ?? plan.Staying.Where(p => p.Target != GameStorage.Ul && p.Game.Code is not null).Select(p => p.FinalName).FirstOrDefault();
        if (example is not null) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewNamingExample, example), null, null));
        lines.Add(new ReviewLine(isNew ? Strings.Client_ReviewNamingNeedsNew : Strings.Client_ReviewNamingAnyOpl, null, null));

        // "Manter alguns" that changes the format: the staying games that change name.
        var today = GameNaming.For(plan.Stick.FileSystem);
        int renames = plan.Renames;
        if (plan.Formats && plan.Naming != today && renames > 0)
        {
            var (from, to) = isNew ? (Strings.Client_ReviewNameOld, Strings.Client_ReviewNameNew) : (Strings.Client_ReviewNameNew, Strings.Client_ReviewNameOld);
            lines.Add(new ReviewLine(renames == 1
                ? string.Format(Format.PtBr, Strings.Client_ReviewChangeOne, from, to)
                : string.Format(Format.PtBr, Strings.Client_ReviewChangeMany, renames, from, to), null, null));
        }
        return new ReviewBlock(Strings.Client_ReviewBlockNaming, summary, lines, false);
    }

    private static ReviewBlock? Todo(ClientPlan plan, string stickName, bool fillArt)
    {
        var lines = new List<ReviewLine>();
        int staying = plan.Staying.Count;
        if (plan.Formats)
        {
            var backup = Format.Size(plan.BackupBytes);
            if (staying == 1) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoBackupOne, backup), null, null));
            else if (staying > 1) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoBackupMany, staying, backup), null, null));
            else if (plan.BackupBytes > 0) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoBackupOther, backup), null, null));
            lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoFormat, stickName, FileSystemOf(plan)), null, null));
            if (staying == 1) lines.Add(new ReviewLine(Strings.Client_ReviewDoReturnOne, null, null));
            else if (staying > 1) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoReturnMany, staying), null, null));
        }
        else
        {
            int fixes = plan.Renames;
            if (fixes == 1) lines.Add(new ReviewLine(Strings.Client_ReviewDoFixOne, null, null));
            else if (fixes > 1) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoFixMany, fixes), null, null));
            if (plan.Leaving.Count == 1) lines.Add(new ReviewLine(Strings.Client_ReviewDoDuplicateOne, null, null));
            else if (plan.Leaving.Count > 1) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoDuplicateMany, plan.Leaving.Count), null, null));
            if (plan.DeletedStrays.Count == 1) lines.Add(new ReviewLine(Strings.Client_ReviewDoStrayOne, null, null));
            else if (plan.DeletedStrays.Count > 1) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoStrayMany, plan.DeletedStrays.Count), null, null));
        }
        var copies = plan.Entering.Count + plan.EnteringPs1.Count;
        if (copies == 1) lines.Add(new ReviewLine(Strings.Client_ReviewDoCopyOne, null, null));
        else if (copies > 1) lines.Add(new ReviewLine(string.Format(Format.PtBr, Strings.Client_ReviewDoCopyMany, copies), null, null));

        // Games whose art is fixed: filled from the catalog, or picked by hand for a game that stays.
        var stayingCodes = plan.Staying.Where(p => p.Game.Code is not null)
            .ToDictionary(p => p.Key, p => p.Game.Code!.Value.Value, StringComparer.OrdinalIgnoreCase);
        var filled = plan.ArtToFill.ToHashSet(StringComparer.OrdinalIgnoreCase);
        int art = filled.Count + plan.ManualArt.Keys.Count(k => stayingCodes.TryGetValue(k, out var code) && !filled.Contains(code));
        if (fillArt || art > 0) lines.Add(new ReviewLine(Strings.Client_ReviewDoArt, null, art > 0 ? Format.Games(art) : null));

        return lines.Count == 0 ? null : new ReviewBlock(Strings.Client_ReviewBlockTodo, "", lines, false);
    }
}
