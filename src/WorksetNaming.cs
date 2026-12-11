using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RevitLinkWorksets
{
    internal sealed class WorksetSuggestion
    {
        internal WorksetSuggestion(string name, string reason, bool matchedExisting = false)
        {
            Name = name;
            Reason = reason;
            MatchedExisting = matchedExisting;
        }

        internal string Name { get; }
        internal string Reason { get; }
        internal bool MatchedExisting { get; }
    }

    internal static class WorksetNaming
    {
        private static readonly Regex LinkPrefix = new Regex(
            @"^(?<prefix>(?:[0-9]+[\s_-]+)?(?:связи|links?)(?:[\s_-]+(?<rvt>rvt|revit))?(?<separator>[\s_-]+)(?:[0-9]{1,6}(?<separator>[\s_-]+))?)(?<body>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Token = new Regex(@"[Vv][0-9]+(?:\.[0-9]+)+(?![\p{L}\p{Nd}])|[\p{L}\p{Nd}]+");
        private static readonly Regex Version = new Regex(@"^V[0-9]+(?:\.[0-9]+)*$");
        private static readonly Regex Building = new Regex(@"^[KК][0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex InvalidCharacters = new Regex(@"[{}\[\]|;<>?`~\p{Cc}]+");
        private static readonly HashSet<string> Stages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PP", "PD", "RD", "ПП", "ПД", "РД"
        };
        private static readonly HashSet<string> OtherFormats = new HashSet<string>(StringComparer.Ordinal)
        {
            "DWG", "DXF", "DWF", "DGN", "IFC", "PDF", "SAT", "NWC"
        };
        private const string DefaultPrefix = "00_Связи_RVT_";
        private const string Coordination = "KOORD";

        internal static WorksetSuggestion[] Suggest(IReadOnlyList<string> files, IEnumerable<string> worksetNames)
        {
            var worksets = worksetNames.Select(name => new WorksetName(name)).ToList();
            var links = files.Select(name => new LinkName(name)).ToList();
            var duplicateBodies = new HashSet<string>(links.GroupBy(link => link.Key)
                .Where(group => group.Count() > 1).Select(group => group.Key), StringComparer.Ordinal);
            var examplesBySection = worksets.Where(workset => workset.CanMatch && workset.Prefix.Length > 0)
                .ToLookup(workset => workset.Section, StringComparer.Ordinal);
            var reserved = new HashSet<string>(worksets.Select(workset => workset.Name), StringComparer.OrdinalIgnoreCase);
            var suggestions = new WorksetSuggestion[links.Count];

            for (int i = 0; i < links.Count; i++)
            {
                LinkName link = links[i];
                var candidates = worksets.Select(workset => new { workset.Name, Score = Score(link, workset) })
                    .Where(candidate => candidate.Score > 0).OrderByDescending(candidate => candidate.Score).ToList();
                if (candidates.Count > 0)
                {
                    var best = candidates[0];
                    if ((candidates.Count > 1 && best.Score == candidates[1].Score) ||
                        (duplicateBodies.Contains(link.Key) && best.Score < 4))
                    {
                        suggestions[i] = new WorksetSuggestion("", "Совпадение неоднозначно");
                        continue;
                    }

                    string reason = best.Score <= 2 ? "Совпадение с набором без версии" : "Совпадение по имени";
                    suggestions[i] = new WorksetSuggestion(best.Name, reason, true);
                    continue;
                }

                if (link.Key.Length == 0 || duplicateBodies.Contains(link.Key))
                {
                    suggestions[i] = new WorksetSuggestion("", "Укажите назначение вручную");
                    continue;
                }

                string proposed = ProposeName(link, examplesBySection[link.Section]);
                if (proposed.Length == 0)
                    suggestions[i] = new WorksetSuggestion("", "У раздела несколько форматов имени");
                else if (reserved.Add(proposed))
                    suggestions[i] = new WorksetSuggestion(proposed, "Предложено новое имя");
                else
                    suggestions[i] = new WorksetSuggestion("", "Имя уже используется");
            }

            foreach (var group in Enumerable.Range(0, suggestions.Length).Where(i => suggestions[i].MatchedExisting)
                .GroupBy(i => suggestions[i].Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            {
                foreach (int i in group)
                    suggestions[i] = new WorksetSuggestion("", "На этот набор претендует несколько связей");
            }

            return suggestions;
        }

        private static string ProposeName(LinkName link, IEnumerable<WorksetName> examples)
        {
            if (link.Key == Coordination)
                return "00_Связи_KOORD";

            var styles = examples.GroupBy(example => example.Prefix, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count()).ToList();
            if (styles.Count > 1 && styles[0].Count() == styles[1].Count())
                return "";

            string prefix = DefaultPrefix;
            string separator = "_";
            string sectionLabel = link.SectionToken;
            char[] buildingPrefixes = Array.Empty<char>();
            if (styles.Count > 0)
            {
                var matchingStyle = styles[0];
                prefix = matchingStyle.Key;
                separator = matchingStyle.First().Separator;
                sectionLabel = matchingStyle.GroupBy(example => example.SectionToken, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal)
                    .First().Key;
                buildingPrefixes = matchingStyle.SelectMany(example => example.Tokens).Where(token => Building.IsMatch(token))
                    .Select(token => char.ToUpperInvariant(token[0])).Distinct().ToArray();
            }
            else if (link.Section == "AR")
            {
                prefix += "01_";
                sectionLabel = "АР";
            }
            else if (link.Section == "KR")
            {
                prefix += "02_";
                sectionLabel = "КР";
            }

            string safeBody = InvalidCharacters.Replace(link.Body, separator).Replace("_", separator);
            string body = Token.Replace(safeBody, match =>
            {
                if (match.Index == 0)
                    return sectionLabel;
                if (buildingPrefixes.Length == 1 && Building.IsMatch(match.Value))
                    return buildingPrefixes[0] + match.Value.Substring(1);
                return match.Value;
            });
            return prefix + body;
        }

        private static int Score(LinkName link, WorksetName workset)
        {
            if (!workset.CanMatch || link.Key.Length == 0 || workset.Key.Length == 0)
                return 0;
            if (string.Equals(link.Stem, workset.Name, StringComparison.OrdinalIgnoreCase))
                return 5;
            if (link.FullKey == workset.Key)
                return 4;
            if (link.Key == workset.Key)
                return 3;
            if (link.UnversionedFullKey == workset.Key)
                return 2;
            if (link.UnversionedKey == workset.Key)
                return 1;
            return 0;
        }

        private static string[] TokensOf(string value) => Token.Matches(value).Cast<Match>().Select(match => match.Value).ToArray();

        private static string KeyOf(IEnumerable<string> tokens) => string.Join("_", tokens.Select(NormalizeToken));

        private static string UnversionedKeyOf(string[] tokens)
        {
            string[] normalized = tokens.Select(NormalizeToken).ToArray();
            int index = Array.FindLastIndex(normalized, token => Version.IsMatch(token));
            return index > 0 ? string.Join("_", normalized.Where((token, position) => position != index)) : "";
        }

        private static string NormalizeToken(string token)
        {
            const string cyrillic = "АВЕКМНОРСТУХ";
            const string latin = "ABEKMHOPCTYX";
            string value = new string(token.ToUpperInvariant().Select(letter =>
            {
                int index = cyrillic.IndexOf(letter);
                return index < 0 ? letter : latin[index];
            }).ToArray());
            switch (value)
            {
                case "AP":
                    return "AR";
                case "KP":
                    return "KR";
                case "COORD":
                case "KOOPД":
                    return Coordination;
                default:
                    return value;
            }
        }

        private sealed class LinkName
        {
            internal LinkName(string name)
            {
                Stem = name.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase)
                    ? name.Substring(0, name.Length - 4) : name;
                Match[] parts = Token.Matches(Stem).Cast<Match>().ToArray();
                string[] full = parts.Select(part => part.Value).ToArray();
                int stage = Array.FindIndex(full, token => Stages.Contains(token));
                Body = Stem.Trim();
                if (stage >= 0 && stage <= 3 && stage < parts.Length - 1)
                    Body = Stem.Substring(parts[stage + 1].Index).Trim();
                if (full.Length == 3 && full[1].All(char.IsDigit) && NormalizeToken(full.Last()) == Coordination)
                    Body = full.Last();

                string[] bodyTokens = TokensOf(Body);
                SectionToken = bodyTokens.FirstOrDefault() ?? "";
                Section = NormalizeToken(SectionToken);
                FullKey = KeyOf(full);
                Key = KeyOf(bodyTokens);
                UnversionedFullKey = UnversionedKeyOf(full);
                UnversionedKey = UnversionedKeyOf(bodyTokens);
            }

            internal string Stem { get; }
            internal string Body { get; }
            internal string SectionToken { get; }
            internal string Section { get; }
            internal string FullKey { get; }
            internal string UnversionedFullKey { get; }
            internal string Key { get; }
            internal string UnversionedKey { get; }
        }

        private sealed class WorksetName
        {
            internal WorksetName(string name)
            {
                Name = name;
                Match match = LinkPrefix.Match(name);
                Prefix = match.Groups["prefix"].Value;
                Separator = match.Groups["separator"].Value;
                Tokens = TokensOf(match.Success ? match.Groups["body"].Value : name);
                SectionToken = Tokens.FirstOrDefault() ?? "";
                Section = NormalizeToken(SectionToken);
                CanMatch = !match.Success || match.Groups["rvt"].Success || !OtherFormats.Contains(Section);
                Key = KeyOf(Tokens);
            }

            internal string Name { get; }
            internal string Prefix { get; }
            internal string Separator { get; }
            internal bool CanMatch { get; }
            internal string[] Tokens { get; }
            internal string SectionToken { get; }
            internal string Section { get; }
            internal string Key { get; }
        }
    }
}
