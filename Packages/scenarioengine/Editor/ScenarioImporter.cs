using System;
using System.Collections.Generic;
using System.IO;

using UnityEngine;

using UnityEditor;
using UnityEditor.AssetImporters;

namespace ScenarioEngine.Editor
{
    [ScriptedImporter(3, Extension)]
    public class ScenarioImporter : ScriptedImporter
    {
        public const string Extension = "scn";
        public const string DottedExtension = "." + Extension;
        public const string OldDottedExtension = ".scenario";

        private const string IconGuid = "afb51370ce54d8f48ba8d90e168e070f";

        public static bool IsTextScenarioPath(string path) =>
            path != null && path.EndsWith(DottedExtension, StringComparison.OrdinalIgnoreCase);

        internal static Texture2D LoadIcon() =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(IconGuid));

        public override void OnImportAsset(AssetImportContext ctx)
        {
            string fileContent = File.ReadAllText(ctx.assetPath);
            TextAsset textAsset = new TextAsset(fileContent);
            ctx.AddObjectToAsset("main", textAsset, LoadIcon());
            ctx.SetMainObject(textAsset);

            string scenarioId = Path.GetFileNameWithoutExtension(ctx.assetPath);
            bool valid = ScenarioTextParser.TryParse(fileContent, scenarioId, out _, out List<string> errors, textAsset);
            if (!valid)
            {
                Debug.LogError(
                    $"[ScenarioImporter] '{ctx.assetPath}' imported with {errors.Count} issue(s). " +
                    $"See errors above for line-number details.", textAsset);
            }
            else
            {
                Debug.Log($"[ScenarioImporter] '{scenarioId}' imported successfully.", textAsset);
            }
        }
    }
}