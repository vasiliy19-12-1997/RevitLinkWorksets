using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitLinkWorksets
{
    internal static class WorksetNamingChecks
    {
        private const string K1 = "SKUG-26_PP_AR_K1_fsd_V3.rvt";
        private const string K6 = "SKUG-26_PP_AR_K6_fsd_V2.rvt";
        private const string K1Workset = "00_Связи_RVT_01_АР_К1_fsd_V3";

        private static int Main()
        {
            var checks = new Dictionary<string, Action>
            {
                ["Screenshot example"] = () => Expect(Suggest(K1, K1Workset), K1Workset, true),
                ["Different buildings stay separate"] = () =>
                    Expect(Suggest(K6, K1Workset), "00_Связи_RVT_01_АР_К6_fsd_V2", false),
                ["Older version is not reused"] = () =>
                    Expect(Suggest(K1, "00_Связи_RVT_01_АР_К1_fsd_V2"), K1Workset, false),
                ["Workset without a version"] = () =>
                    Expect(Suggest(K1, "00_Связи_RVT_01_АР_К1_fsd"), "00_Связи_RVT_01_АР_К1_fsd", true),
                ["Full-name workset without a version"] = () =>
                    Expect(Suggest(K1, "00_Связи_RVT_01_SKUG-26_PP_AR_K1_fsd"),
                        "00_Связи_RVT_01_SKUG-26_PP_AR_K1_fsd", true),
                ["Versioned match wins"] = () =>
                    Expect(Suggest(K1, K1Workset, "00_Связи_RVT_02_АР_К1_fsd"), K1Workset, true),
                ["Exact full name wins"] = () =>
                    Expect(Suggest(K1, K1Workset, "SKUG-26_PP_AR_K1_fsd_V3"), "SKUG-26_PP_AR_K1_fsd_V3", true),
                ["A second equal match requires input"] = () =>
                    Expect(Suggest(K1, K1Workset, "00_Связи_RVT_02_AR_K1_fsd_V3"), "", false),
                ["Coordination aliases"] = () =>
                    Expect(Suggest("SKUG-26_KOORD.rvt", "00_Связи_КООРД"), "00_Связи_КООРД", true),
                ["Coordination workset without RVT code"] = () =>
                    Expect(Suggest("SKUG-26_KOORD.rvt", K1Workset), "00_Связи_KOORD", false),
                ["Section-specific coordination stays in that section"] = () =>
                    Expect(Suggest("SKUG-26_PP_AR_KOORD.rvt", "00_Связи_KOORD"), "00_Связи_RVT_01_АР_KOORD", false),
                ["DWG workset is not an RVT match or naming example"] = () =>
                    Expect(Suggest("DWG.rvt", "00_Связи_DWG"), "00_Связи_RVT_DWG", false),
                ["Unrelated workset is ignored"] = () =>
                    Expect(Suggest("Structure - Tower 02.rvt", "Tower 01"), "00_Связи_RVT_Structure - Tower 02", false),
                ["Discipline prefix on its own does not match"] = () =>
                    Expect(Suggest(K1, "00_Связи_RVT_01_АР"), "00_Связи_RVT_01_АР_K1_fsd_V3", false),
                ["Unnumbered project style"] = () =>
                    Expect(Suggest(K6, "Links-AR-K1-fsd-V3"), "Links-AR-K6-fsd-V2", false),
                ["Section code stays the same for multiple new names"] = () =>
                {
                    var suggestions = WorksetNaming.Suggest(new[] { K6, "SKUG-26_PP_AR_K8_fsd_V3.rvt" },
                        new[] { K1Workset, "00_Связи_RVT_02_КР_Номер связи" });
                    Expect(suggestions[0], "00_Связи_RVT_01_АР_К6_fsd_V2", false);
                    Expect(suggestions[1], "00_Связи_RVT_01_АР_К8_fsd_V3", false);
                },
                ["Contractual section codes without examples"] = () =>
                {
                    Expect(Suggest(K6), "00_Связи_RVT_01_АР_K6_fsd_V2", false);
                    Expect(Suggest("SKUG-26_PD_KR_K1.rvt", K1Workset), "00_Связи_RVT_02_КР_K1", false);
                },
                ["Another section can adopt its workset code from examples"] = () =>
                    Expect(Suggest("SKUG-26_RD_OV_K2.rvt", K1Workset, "00_Связи_RVT_04_OV_K1"),
                        "00_Связи_RVT_04_OV_K2", false),
                ["Unfamiliar section does not borrow the AR code"] = () =>
                    Expect(Suggest("SKUG-26_RD_OV_K2.rvt", K1Workset), "00_Связи_RVT_OV_K2", false),
                ["Placeholder in other section provides a style, not an assignment"] = () =>
                    Expect(Suggest("SKUG-26_PP_KR_K1.rvt", "00_Связи_RVT_02_КР_Номер связи"), "00_Связи_RVT_02_КР_K1", false),
                ["Majority uses examples from the same section"] = () =>
                    Expect(Suggest(K6, K1Workset, "00_Связи_RVT_01_АР_К7_fsd_V3", "Links-AR-K8-fsd-V3",
                        "00_Связи_RVT_02_КР_Номер связи"), "00_Связи_RVT_01_АР_К6_fsd_V2", false),
                ["Tied codes in the same section require input"] = () =>
                    Expect(Suggest(K6, K1Workset, "00_Связи_RVT_07_АР_К7_fsd_V3"), "", false),
                ["Decimal versions and annotations stay intact"] = () =>
                    Expect(Suggest("SKUG-26_PP_AR_K3_fsd_V3.3 (RAL1015).rvt", K1Workset),
                        "00_Связи_RVT_01_АР_К3_fsd_V3.3 (RAL1015)", false),
                ["Decimal version is distinct from an underscore suffix"] = () =>
                    Expect(Suggest("SKUG-26_PP_AR_K3_fsd_V3.3 (RAL1015).rvt", "00_Связи_RVT_01_АР_К3_fsd_V3_3 (RAL1015)"),
                        "00_Связи_RVT_01_АР_К3_fsd_V3.3 (RAL1015)", false),
                ["Versionless match still requires the same annotation"] = () =>
                    Expect(Suggest("SKUG-26_PP_AR_K3_fsd_V3.3 (RAL1015).rvt",
                        "00_Связи_RVT_01_АР_К3_fsd (RAL1015)", "00_Связи_RVT_01_АР_К3_fsd (RAL1016)"),
                        "00_Связи_RVT_01_АР_К3_fsd (RAL1015)", true),
                ["The screenshot batch uses 9 existing worksets and creates 1"] = ScreenshotBatch,
                ["Duplicate short names require a choice"] = () =>
                    ExpectManual(new[] { K1, "OTHER-26_PD_AR_K1_fsd_V3.rvt" }, K1Workset),
                ["Duplicate short names without a workset require a choice"] = () =>
                    ExpectManual(new[] { K1, "OTHER-26_PD_AR_K1_fsd_V3.rvt" }),
                ["Shared versionless target requires a choice"] = () =>
                    ExpectManual(new[] { K1, "SKUG-26_PP_AR_K1_fsd_V4.rvt" }, "00_Связи_RVT_01_АР_К1_fsd"),
                ["Distinct full-name matches may coexist"] = () =>
                {
                    var suggestions = WorksetNaming.Suggest(new[] { K1, "OTHER-26_PD_AR_K1_fsd_V3.rvt" },
                        new[] { "SKUG-26_PP_AR_K1_fsd_V3", "OTHER-26_PD_AR_K1_fsd_V3" });
                    Expect(suggestions[0], "SKUG-26_PP_AR_K1_fsd_V3", true);
                    Expect(suggestions[1], "OTHER-26_PD_AR_K1_fsd_V3", true);
                },
                ["Empty match key needs manual input"] = () => Expect(Suggest("{}.rvt"), "", false),
            };

            int failed = 0;
            foreach (var check in checks)
            {
                try
                {
                    check.Value();
                    Console.WriteLine("PASS  " + check.Key);
                }
                catch (Exception exception)
                {
                    failed++;
                    Console.WriteLine("FAIL  " + check.Key + " — " + exception.Message);
                }
            }
            Console.WriteLine($"{checks.Count - failed}/{checks.Count} passed.");
            return failed == 0 ? 0 : 1;
        }

        private static void ScreenshotBatch()
        {
            string[] suffixes =
            {
                "K1_fsd_V3", "K2_fsd_V3", "K3_fsd_V3.3 (RAL1015)", "K4_fsd_V3", "K5_fsd_V4",
                "K6_fsd_V2", "K7_fsd_V3", "K8_fsd_V3", "STB_fsd_V4"
            };
            const string prefix = "00_Связи_RVT_01_АР_";
            string[] files = new[] { "SKUG-26_KOORD.rvt" }
                .Concat(suffixes.Select(suffix => "SKUG-26_PP_AR_" + suffix + ".rvt")).ToArray();
            string[] worksets = new[] { "00_Связи_DWG", "00_Связи_KOORD", "00_Связи_RVT_02_КР_Номер связи" }
                .Concat(suffixes.Select(suffix => prefix + suffix.Replace("K5_fsd_V4", "K5_fsd_V3")))
                .Concat(Enumerable.Range(1, 8).Select(number => prefix + "PL_K" + number))
                .ToArray();
            WorksetSuggestion[] suggestions = WorksetNaming.Suggest(files, worksets);
            Expect(suggestions[0], "00_Связи_KOORD", true);
            for (int i = 0; i < suffixes.Length; i++)
                Expect(suggestions[i + 1], prefix + suffixes[i], suffixes[i] != "K5_fsd_V4");
        }

        private static WorksetSuggestion Suggest(string file, params string[] worksets) =>
            WorksetNaming.Suggest(new[] { file }, worksets).Single();

        private static void ExpectManual(string[] links, params string[] worksets)
        {
            foreach (WorksetSuggestion suggestion in WorksetNaming.Suggest(links, worksets))
                Expect(suggestion, "", false);
        }

        private static void Expect(WorksetSuggestion actual, string name, bool existing)
        {
            if (actual.Name != name || actual.MatchedExisting != existing)
                throw new InvalidOperationException($"Expected «{name}» (existing: {existing}), " +
                    $"got «{actual.Name}» (existing: {actual.MatchedExisting}).");
        }
    }
}
