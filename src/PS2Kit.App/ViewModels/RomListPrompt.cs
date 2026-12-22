using PS2Kit.App.Errors;
using PS2Kit.App.Services;
using PS2Kit.Core;
using PS2Kit.Core.Redump;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The same question on every screen that compares with a list of originals: the kept list when there is one; without it,
/// "Baixar a lista agora?" (Sim downloads it from libretro-database; Não lets the person choose a file they already have).
/// Every failure is told through <c>say</c>, with what to do; null means there is no list to use now.
/// </summary>
public sealed class RomListPrompt(IDialogService dialogs, RomListKind kind,
    Func<RedumpList?> load, Func<CancellationToken, Task<RedumpList>> download, Func<string, RedumpList> import, Action<string?> say)
{
    /// <summary>The kept list, or the one downloaded or chosen now.</summary>
    public async Task<RedumpList?> ObtainAsync(CancellationToken ct = default)
    {
        try
        {
            // Reading the kept list takes a moment (megabytes of XML): off the screen thread.
            if (await Task.Run(load) is { } kept) return kept;
        }
        catch (RedumpListException e) { say(ErrorReporter.DoText(e)); }   // a damaged copy: getting it again fixes it
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { say(ErrorReporter.Banner(e, Strings.Hash_RedumpSavedUnreadable)); }

        if (dialogs.Confirm(AskText(kind))) return await DownloadAsync(ct);
        return await ChooseAsync();
    }

    /// <summary>"Baixar a lista": downloads now, even when one is kept (a newer copy replaces it only after it reads whole).</summary>
    public async Task<RedumpList?> DownloadAsync(CancellationToken ct = default)
    {
        say(string.Format(Format.Culture, Strings.Lists_Downloading, kind.DisplayName));
        try
        {
            var list = await download(ct);
            say(null);
            return list;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { say(null); }
        catch (RedumpListException e) { say(ErrorReporter.DoText(e)); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            say(ErrorReporter.Banner(e, Strings.Lists_DownloadFailed));
        }
        return null;
    }

    /// <summary>"Escolher a lista…": a file the person already has (from the Redump or No-Intro site, or a copy of the libretro one).</summary>
    public async Task<RedumpList?> ChooseAsync()
    {
        var path = dialogs.PickFile(string.Format(Format.Culture, Strings.Lists_ChooseTitle, kind.DisplayName), Strings.Hash_RedumpFilter);
        if (path is null) return null;
        try
        {
            var list = await Task.Run(() => import(path));
            say(null);
            return list;
        }
        catch (RedumpListException e) { say(ErrorReporter.DoText(e)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { say(ErrorReporter.Banner(e, Strings.Hash_RedumpImportFailed)); }
        return null;
    }

    /// <summary>The question, with the console, who made the list, the size and the credit.</summary>
    public static string AskText(RomListKind kind) =>
        string.Format(Format.Culture, Strings.Lists_Ask, kind.DisplayName, kind.Source, kind.ApproxMegabytes);
}
