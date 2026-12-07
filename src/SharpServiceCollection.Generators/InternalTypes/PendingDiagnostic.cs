using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace SharpServiceCollection.InternalTypes;

internal readonly record struct SourceLocationInfo
{
    public required string FilePath { get; init; }
    public required TextSpan TextSpan { get; init; }
    public required LinePositionSpan LineSpan { get; init; }

    public static SourceLocationInfo? From(Location? location)
    {
        if (location is null || !location.IsInSource)
        {
            return null;
        }

        var lineSpan = location.GetLineSpan();
        return new SourceLocationInfo
        {
            FilePath = lineSpan.Path,
            TextSpan = location.SourceSpan,
            LineSpan = lineSpan.Span
        };
    }

    public Location ToLocation() => Location.Create(FilePath, TextSpan, LineSpan);
}

internal readonly record struct PendingDiagnostic
{
    public required string DiagnosticId { get; init; }
    public required SourceLocationInfo? Location { get; init; }
    public required string Arg0 { get; init; }
    public string? Arg1 { get; init; }
}
