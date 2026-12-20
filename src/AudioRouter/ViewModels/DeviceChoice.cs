namespace AudioRouter.ViewModels;

public sealed class DeviceChoice
{
    public string? Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;

    public override string ToString() => Label;
}
