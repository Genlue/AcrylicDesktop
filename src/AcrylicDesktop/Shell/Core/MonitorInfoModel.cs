namespace AcrylicDesktop.Shell.Core;

public sealed record MonitorInfoModel
{
    public required string StableId { get; init; }
    public required string DeviceName { get; init; }
    public required string FriendlyName { get; init; }
    public required bool IsPrimary { get; init; }
    public required PixelRect Bounds { get; init; }
    public required PixelRect WorkArea { get; init; }
    public required uint DpiX { get; init; }
    public required uint DpiY { get; init; }

    public double ScaleFactor => DpiX / 96.0;
    public int ScalePercent => (int)Math.Round(ScaleFactor * 100.0);
}

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
}
