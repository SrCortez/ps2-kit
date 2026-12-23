namespace PS2Kit.App.ViewModels;

/// <summary>The credits window: what the program downloads when needed and the libraries that travel inside it.</summary>
public sealed record CreditsViewModel(IReadOnlyList<CreditRow> Downloaded, IReadOnlyList<CreditRow> Bundled);
