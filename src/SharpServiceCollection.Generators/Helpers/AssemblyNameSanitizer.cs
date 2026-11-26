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

    internal static string SanitizeIdentifier(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "_";
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        }

        if (char.IsDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }
}
