using System.Text.RegularExpressions;
using System.IO;

namespace STOAzerothStudio;

public sealed class TextureReference
{
    public string Name { get; init; } = "";
    public string FullPath { get; init; } = "";
    public string RelativePath { get; init; } = "";
    public string TextureType { get; init; } = "Unknown";
    public string MatchKind { get; init; } = "LIBRARY";
    public int Score { get; init; }
}

public static class TextureResolver
{
    private const int MinimumSuggestionScore = 45;

    private static readonly IReadOnlyDictionary<string, string> TermAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ships"] = "ship",
            ["brg"] = "borg"
        };

    private static readonly HashSet<string> IgnoredTerms =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "geo", "object", "model", "skin", "tex", "texture",
            "library", "asset", "assets", "all", "type"
        };

    private static readonly HashSet<string> VariantTerms =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "damage", "damaged", "internal", "mirror", "pipes",
            "balloon", "vista"
        };

    public static IReadOnlyList<TextureReference> FindSuggestions(
        MsetParseResult result,
        TextureLibraryIndex index)
    {
        string[] tokens = BuildTokens(result).ToArray();
        if (tokens.Length == 0 || index.Entries.Count == 0)
            return Array.Empty<TextureReference>();

        return index.Entries
            .Select(entry => new
            {
                Entry = entry,
                ExactMaterial = IsDeclaredMaterial(entry, result.MaterialFamilies),
                Score = Score(entry, tokens)
            })
            .Select(item => new
            {
                item.Entry,
                item.ExactMaterial,
                Score = item.Score + (item.ExactMaterial ? 10000 : 0)
            })
            .Where(item => item.ExactMaterial || item.Score >= MinimumSuggestionScore)
            .OrderByDescending(item => item.ExactMaterial)
            .ThenByDescending(item => item.Score)
            .ThenBy(item => item.Entry.Name, StringComparer.OrdinalIgnoreCase)
            .Take(250)
            .Select(item => new TextureReference
            {
                Name = item.Entry.Name,
                FullPath = item.Entry.FullPath,
                RelativePath = item.Entry.RelativePath,
                TextureType = item.Entry.TextureType,
                MatchKind = item.ExactMaterial ? "MSET MATERIAL" : "SUGGESTED",
                Score = item.Score
            })
            .ToArray();
    }

    public static IReadOnlyList<TextureReference> Search(
        TextureLibraryIndex index,
        string query,
        int maximum = 25000)
    {
        string value = query.Trim();
        IEnumerable<TextureReference> entries = index.Entries;

        if (!string.IsNullOrWhiteSpace(value))
        {
            entries = entries.Where(entry =>
                entry.Name.Contains(value, StringComparison.OrdinalIgnoreCase) ||
                entry.RelativePath.Contains(value, StringComparison.OrdinalIgnoreCase) ||
                entry.TextureType.Contains(value, StringComparison.OrdinalIgnoreCase));
        }

        return entries.Take(maximum).ToArray();
    }

    private static IEnumerable<string> BuildTokens(MsetParseResult result)
    {
        var candidates = new List<string> { result.AssetName };
        candidates.AddRange(result.References
            .Where(reference => reference.Path.EndsWith(
                ".Geo2",
                StringComparison.OrdinalIgnoreCase))
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Path)));

        return candidates
            .Select(Normalize)
            .Where(token => token.Length >= 5)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsDeclaredMaterial(
        TextureReference entry,
        IReadOnlyList<string> materialFamilies)
    {
        if (materialFamilies.Count == 0)
            return false;

        string familyBaseName = TextureFamilyResolver.GetFamilyBaseName(entry.Name);
        return materialFamilies.Contains(
            familyBaseName,
            StringComparer.OrdinalIgnoreCase);
    }

    private static int Score(TextureReference entry, IReadOnlyList<string> tokens)
    {
        string name = Normalize(entry.Name);
        string path = Normalize(entry.RelativePath);
        HashSet<string> nameTerms = BuildTerms(entry.Name);
        HashSet<string> pathTerms = BuildTerms(entry.RelativePath);
        int best = 0;

        foreach (string token in tokens)
        {
            if (name.Equals(token, StringComparison.OrdinalIgnoreCase))
                best = Math.Max(best, 1000);
            else if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
                best = Math.Max(best, 800);
            else if (token.Contains(name, StringComparison.OrdinalIgnoreCase) && name.Length >= 6)
                best = Math.Max(best, 650);
            else if (path.Contains(token, StringComparison.OrdinalIgnoreCase))
                best = Math.Max(best, 500);

            HashSet<string> queryTerms = BuildTerms(token);
            string[] sharedNameTerms = queryTerms
                .Where(nameTerms.Contains)
                .ToArray();

            if (sharedNameTerms.Length == 0)
                continue;

            int termScore = sharedNameTerms.Sum(TermWeight);
            termScore += (sharedNameTerms.Length - 1) * 25;

            if (sharedNameTerms.Length >= 3)
                termScore += 25;

            int pathBonus = queryTerms
                .Where(term => !nameTerms.Contains(term) && pathTerms.Contains(term))
                .Select(term => Math.Max(4, TermWeight(term) / 5))
                .Sum();

            int variantPenalty = nameTerms.Count(term =>
                VariantTerms.Contains(term) && !queryTerms.Contains(term)) * 15;

            best = Math.Max(
                best,
                termScore + Math.Min(pathBonus, 30) - variantPenalty);
        }

        return best;
    }

    private static HashSet<string> BuildTerms(string value)
    {
        string normalized = Normalize(value);

        return Regex.Matches(normalized, "[a-z]+|[0-9]+")
            .Select(match => CanonicalizeTerm(match.Value))
            .Where(term => term.Length >= 2 && !IgnoredTerms.Contains(term))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string CanonicalizeTerm(string term)
    {
        if (term.All(char.IsDigit))
        {
            string withoutLeadingZeros = term.TrimStart('0');
            return withoutLeadingZeros.Length == 0 ? "0" : withoutLeadingZeros;
        }

        return TermAliases.TryGetValue(term, out string? alias)
            ? alias
            : term;
    }

    private static int TermWeight(string term)
    {
        if (term.All(char.IsDigit))
            return term.Length >= 4 ? 30 : 8;

        return term switch
        {
            "borg" or "romulan" or "klingon" or "federation" => 25,
            "control" => 18,
            "small" => 14,
            "ship" or "cube" => 12,
            _ when term.Length >= 7 => 50,
            _ when term.Length >= 6 => 45,
            _ when term.Length >= 5 => 30,
            _ when term.Length >= 4 => 20,
            _ => 0
        };
    }

    private static string Normalize(string value)
    {
        string stem = Path.GetFileNameWithoutExtension(value).ToLowerInvariant();
        stem = Regex.Replace(stem, "^(geo|tex|texture)_", "");
        stem = Regex.Replace(stem, "_(object|skin|model|geo)$", "");
        return Regex.Replace(stem, "[^a-z0-9]+", "_").Trim('_');
    }

    public static void ClearCache() => TextureLibraryIndex.Invalidate();
}
