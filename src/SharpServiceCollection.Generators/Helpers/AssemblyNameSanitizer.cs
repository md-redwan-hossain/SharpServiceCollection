using System.Text;

namespace SharpServiceCollection.Helpers;

internal static class AssemblyNameSanitizer
{
    private const string FallbackAssemblyName = "Assembly";

    internal static string Sanitize(string? assemblyName)
    {
        var name = assemblyName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return FallbackAssemblyName;
        }

        var sb = new StringBuilder(name!.Length);
        var lastWasUnderscore = false;

        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                if (sb.Length == 0 && ch == '_')
                {
                    continue;
                }

                sb.Append(ch);
                lastWasUnderscore = ch == '_';
            }
            else if (sb.Length > 0 && !lastWasUnderscore)
            {
                sb.Append('_');
                lastWasUnderscore = true;
            }
        }

        while (sb.Length > 0 && sb[sb.Length - 1] == '_')
        {
            sb.Length--;
        }

        if (sb.Length == 0)
        {
            return FallbackAssemblyName;
        }

        if (char.IsDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }

    internal static string SanitizeUnique(string? assemblyName)
    {
        var sanitized = Sanitize(assemblyName);
        var raw = assemblyName?.Trim() ?? string.Empty;
        if (string.Equals(sanitized, raw, StringComparison.Ordinal))
        {
            return sanitized;
        }

        return $"{sanitized}_{ComputeFnv1a32Hex(raw)}";
    }

    private static string ComputeFnv1a32Hex(string value)
    {
        unchecked
        {
            uint hash = 2166136261;
            for (var i = 0; i < value.Length; i++)
            {
                hash ^= value[i];
                hash *= 16777619;
            }

            return hash.ToString("x8");
        }
    }
}
