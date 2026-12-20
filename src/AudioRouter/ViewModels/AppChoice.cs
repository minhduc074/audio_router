using System.Windows.Media;
using AudioRouter.Core.Models;
using AudioRouter.Services;

namespace AudioRouter.ViewModels;

public sealed class AppChipViewModel
{
    public AppChipViewModel(AppRef app)
    {
        Ref = app;
    }

    public AppRef Ref { get; }

    public string Title => string.IsNullOrWhiteSpace(Ref.DisplayName) ? Ref.ExeName : Ref.DisplayName;

    public string Subtitle => string.IsNullOrEmpty(Ref.ExePath) ? Ref.ExeName : Ref.ExePath;

    public ImageSource? Icon => IconService.GetExeIcon(Ref.ExePath);
}

public sealed class AppChoice
{
    public string ExeName { get; init; } = string.Empty;
    public string ExePath { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;

    public override string ToString() => Label;
}
