using System.IO;
using ExamCards.Exam;
using UnityEditor;
using UnityEngine;

namespace ExamCards.Editor
{
    /// <summary>
    /// Writes <c>Assets/UI/PickOne/ProblemPalette.uss</c>, the crate colour of every problem slot, from
    /// <see cref="ProblemPaletteColours"/>. Run it after raising <see cref="BoardPalette.ProblemColours"/>; a slot
    /// already there keeps its colour. Headless:
    /// <c>unity command editor invoke_menu --path "Tools/ExamCards/Generate Problem Palette"</c>.
    /// </summary>
    public static class ProblemPaletteGenerator
    {
        [MenuItem("Tools/ExamCards/Generate Problem Palette")]
        public static void Generate()
        {
            var text = ProblemPaletteColours.Uss();
            var path = ProblemPaletteColours.UssPath;
            if (File.Exists(path) && File.ReadAllText(path) == text)
            {
                Debug.Log($"{path} is up to date ({ProblemPaletteColours.Count} colours).");
                return;
            }
            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset(path);
            Debug.Log($"Wrote {path} ({ProblemPaletteColours.Count} colours).");
        }
    }
}
