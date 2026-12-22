using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.ViewModels;

/// <summary>A disk that may be formatted, described as the user has to see it before saying yes.</summary>
public sealed class DiskChoice
{
    /// <summary>From here on a forgotten disk full of things is likely. In decimal, so that it errs on the side of asking.</summary>
    private const long ManyBytes = 64_000_000_000;
    private const long Mib = 1024 * 1024;

    /// <param name="driveType">What Windows says of a letter (<c>G:\</c>). Called here, so never build this on the UI thread.</param>
    public DiskChoice(DiskInfo disk, Func<string, DriveType> driveType)
    {
        Disk = disk;
        Name = NameOf(disk);
        var letters = LettersOf(disk);
        LettersText = letters.Count == 0 ? Strings.Format_NoLetter : string.Join(" e ", letters);
        Volumes = disk.Volumes.Count == 0 ? [Strings.Format_NoPartitions] : disk.Volumes.Select(Describe).ToList();
        ConfirmText = letters.Count == 0 ? Strings.Format_EraseWord : letters[0];

        // Not knowing counts as the worst case: a disk without a letter, a volume that could not be read.
        var removable = letters.Count > 0 && letters.All(l => driveType(l + @"\") == DriveType.Removable);
        var used = disk.Volumes.Count > 0 && disk.Volumes.All(v => UsedBytes(v) is not null) ? disk.Volumes.Sum(v => UsedBytes(v)!.Value) : (long?)null;
        NeedsKnowsAll = !removable || used is null or > ManyBytes;
    }

    public DiskInfo Disk { get; }
    public string Name { get; }
    public string LettersText { get; }

    /// <summary>One line per volume: letter, label, file system and used space.</summary>
    public IReadOnlyList<string> Volumes { get; }

    /// <summary>What the user types: the first letter (<c>G:</c>), or a word when there is none.</summary>
    public string ConfirmText { get; }

    /// <summary>Not removable, a lot of space used, or not known.</summary>
    public bool NeedsKnowsAll { get; }

    public bool IsConfirmedBy(string typed)
    {
        var text = typed.Trim();
        return text.Equals(ConfirmText, StringComparison.OrdinalIgnoreCase)
            || (ConfirmText is [_, ':'] && text.Equals(ConfirmText[..1], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The same disk, with the same things to show and to ask: what was typed for one is still valid for the other.</summary>
    public bool LooksLike(DiskChoice other) =>
        Disk.Identity == other.Disk.Identity && Name == other.Name && ConfirmText == other.ConfirmText
        && NeedsKnowsAll == other.NeedsKnowsAll && Volumes.SequenceEqual(other.Volumes);

    /// <summary>What a screen reader announces for the list item (WPF uses ToString for it).</summary>
    public override string ToString() => $"{Name}, {LettersText}";

    public static string NameOf(DiskInfo disk) => string.Format(Format.Culture, Strings.Format_DiskName,
        string.IsNullOrWhiteSpace(disk.Model) ? Strings.Format_NoModel : disk.Model, Format.Size(disk.SizeBytes));

    /// <summary>Every drive letter of the disk, as <c>G:</c>.</summary>
    public static IReadOnlyList<string> LettersOf(DiskInfo disk) => disk.Volumes
        .SelectMany(LettersOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static IEnumerable<string> LettersOf(VolumeInfo volume) => volume.AccessPaths.Prepend(volume.Root)
        .Where(p => p is [_, ':'] or [_, ':', '\\'] && char.IsAsciiLetter(p[0]))
        .Select(p => p![..2].ToUpperInvariant()).Distinct();

    /// <summary>Null when it is not known. A locked volume may say 0 of 0, which is not "empty".</summary>
    private static long? UsedBytes(VolumeInfo v) =>
        v.SizeBytes <= 0 || v.FreeBytes < 0 || v.FreeBytes > v.SizeBytes || string.IsNullOrWhiteSpace(v.FileSystem)
        || v.FileSystem.Equals("RAW", StringComparison.OrdinalIgnoreCase)
            ? null
            : v.SizeBytes - v.FreeBytes;

    private static string Describe(VolumeInfo v)
    {
        var letters = string.Join(", ", LettersOf(v));
        var place = letters.Length > 0 ? letters : Strings.Format_NoLetter;
        var label = string.IsNullOrWhiteSpace(v.Label) ? Strings.Drive_NoLabel : v.Label;
        if (UsedBytes(v) is not { } used) return string.Format(Format.Culture, Strings.Format_VolumeUnread, place, label);
        return string.Format(Format.Culture, Strings.Format_Volume, place, label, v.FileSystem,
            used < Mib ? Strings.Format_UnderOneMb : Format.Size(used), Format.Size(v.SizeBytes));
    }
}

/// <summary>A disk that cannot be chosen, and why.</summary>
public sealed record RefusedDisk(string Name, string Reason)
{
    public override string ToString() => $"{Name}. {Reason}";
}

/// <summary>A formatting goal, as a radio button.</summary>
public sealed partial class ObjectiveChoice(FormatProfile profile, Action<ObjectiveChoice> choose) : ObservableObject
{
    private bool _isChosen;

    public FormatProfile Profile { get; } = profile;

    public string Phrase => Profile.Id switch
    {
        ProfileId.Ps2ExFat => Strings.Format_PhrasePs2ExFat,
        ProfileId.Ps2Fat32 => Strings.Format_PhrasePs2Fat32,
        ProfileId.Ps2HddExFat => Strings.Format_PhrasePs2Hdd,
        _ => Strings.Format_PhrasePs3Fat32,
    } + (Profile.ConfirmedOnConsole ? "" : " " + Strings.Format_NotConfirmed);

    /// <summary>Bound two-way. Only "true" means something: buttons also push "false" when the screen is put away.</summary>
    public bool IsChosen
    {
        get => _isChosen;
        set { if (value) choose(this); }
    }

    internal void Show(bool chosen) => SetProperty(ref _isChosen, chosen, nameof(IsChosen));

    /// <summary>What the screen reader says for the item, instead of the type name.</summary>
    public override string ToString() => Phrase;
}
