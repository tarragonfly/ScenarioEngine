using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

using Newtonsoft.Json;

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    public sealed class ScenarioBuildValidator : IPreprocessBuildWithReport
    {
        private static Action s_beginProjectValidation;
        private static Action<CommandBase, string, int, int, ScenarioValidationResult> s_validateCommandValues;
        private static Action<CommandBase, string, int, int, ScenarioValidationResult> s_validateCommandResources;
        private static Action<ScenarioValidationResult> s_validateProjectBindings;
        private static Action<ScenarioValidationResult> s_validateBuildScenes;
        private static int s_openGeneratedContentScopes;

        public int callbackOrder => 0;

        public static void RegisterProjectValidationCallbacks(Action beginValidation,
            Action<CommandBase, string, int, int, ScenarioValidationResult> validateCommandValues,
            Action<CommandBase, string, int, int, ScenarioValidationResult> validateCommandResources,
            Action<ScenarioValidationResult> validateProjectBindings,
            Action<ScenarioValidationResult> validateBuildScenes)
        {
            s_beginProjectValidation = beginValidation;
            s_validateCommandValues = validateCommandValues;
            s_validateCommandResources = validateCommandResources;
            s_validateProjectBindings = validateProjectBindings;
            s_validateBuildScenes = validateBuildScenes;
        }

        public static void BeginProjectValidation()
        {
            if (s_openGeneratedContentScopes > 0) return;
            s_beginProjectValidation?.Invoke();
        }

        public static IDisposable SuppressResourceAndBindingValidationForGeneratedContent()
        {
            s_openGeneratedContentScopes++;
            return new GeneratedContentValidationScope();
        }

        private static void EndGeneratedContentSuppression()
        {
            s_openGeneratedContentScopes--;
        }

        public static void ValidateProjectCommandValues(CommandBase command, string assetPath, int line,
            int commandIndex, ScenarioValidationResult result)
        {
            if (s_validateCommandValues == null) return;
            try
            {
                s_validateCommandValues(command, assetPath, line, commandIndex, result);
            }
            catch (Exception exception)
            {
                result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                    "SCN-PROJECT-COMMAND-VALIDATOR", $"Project command validation failed: {exception.Message}",
                    assetPath, line, commandIndex));
            }
        }

        public static void ValidateProjectCommandResources(CommandBase command, string assetPath, int line,
            int commandIndex, ScenarioValidationResult result)
        {
            if (s_openGeneratedContentScopes > 0) return;
            if (s_validateCommandResources == null) return;
            try
            {
                s_validateCommandResources(command, assetPath, line, commandIndex, result);
            }
            catch (Exception exception)
            {
                result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                    "SCN-PROJECT-RESOURCE-VALIDATOR", $"Project resource validation failed: {exception.Message}",
                    assetPath, line, commandIndex));
            }
        }

        public static void ValidateProjectBindings(ScenarioValidationResult result)
        {
            if (s_openGeneratedContentScopes > 0) return;
            if (s_validateProjectBindings == null) return;
            try
            {
                s_validateProjectBindings(result);
            }
            catch (Exception exception)
            {
                result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                    "SCN-PROJECT-BINDING-VALIDATOR", $"Project scene validation failed: {exception.Message}"));
            }
        }

        internal static void ValidateProjectBuildScenes(ScenarioValidationResult result)
        {
            if (s_validateBuildScenes == null) return;
            try
            {
                s_validateBuildScenes(result);
            }
            catch (Exception exception)
            {
                result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                    "SCN-PROJECT-BUILD-SCENE-VALIDATOR",
                    $"Project build scene validation failed: {exception.Message}"));
            }
        }

        private sealed class GeneratedContentValidationScope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                EndGeneratedContentSuppression();
            }
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            if (!ScenarioEngineSettings.IsSetUpInProject) return;
            ScenarioValidationResult result = ValidateProject(updateDatabase: false);
            ValidatePlayerWiring(result);
            result.SortDiagnostics();
            if (result.HasErrors)
                throw new BuildFailedException(FormatFailure(result));
        }

        [MenuItem("Tools/Scenario Engine/Validate All Scenarios")]
        public static void ValidateAllFromMenu()
        {
            ScenarioValidationResult result = ValidateProject(updateDatabase: true);
            ValidatePlayerWiring(result);
            result.SortDiagnostics();
            LogDiagnostics(result);
            if (!result.HasErrors) Debug.Log("[ScenarioValidation] All narrative content is valid.");
        }

        public static void ValidateFromCommandLine()
        {
            RunBatchCommand(ValidateAndWriteCommandLineReport);
        }

        public static void RunBatchCommand(Action command)
        {
            if (!Application.isBatchMode)
            {
                command();
                return;
            }
            if (Array.Exists(Environment.GetCommandLineArgs(), static argument =>
                    string.Equals(argument, "-quit", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Omit -quit: narrative batch commands exit after editor scene callbacks complete.");

            EditorApplication.delayCall += () =>
            {
                int exitCode = 0;
                try { command(); }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    exitCode = 1;
                }

                ExitOnTheNextEditorTick(exitCode);
            };
        }

        private static void ExitOnTheNextEditorTick(int exitCode)
        {
            EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
        }

        private static void ValidateAndWriteCommandLineReport()
        {
            ScenarioValidationResult result = ValidateProject(updateDatabase: true);
            ValidatePlayerWiring(result);
            result.SortDiagnostics();
            string path = "Logs/scenario-diagnostics.json";
            string[] args = Environment.GetCommandLineArgs();
            for (int index = 0; index < args.Length; index++)
            {
                if (args[index] != "-scenarioDiagnostics") continue;
                if (++index >= args.Length || args[index].StartsWith("-", StringComparison.Ordinal))
                    throw new ArgumentException("-scenarioDiagnostics requires an output path.");
                path = args[index];
            }
            WriteDiagnosticSummary(result, path);
            LogDiagnostics(result);
            if (result.HasErrors) throw new InvalidOperationException(FormatFailure(result));
        }

        public static ScenarioValidationResult ValidateProject(bool updateDatabase)
        {
            string repairError = ScenarioStableIds.RepairSaved();
            ScenarioValidationResult result = ScenarioProjectValidator.Validate();
            if (repairError != null) result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                "SCN-STABLE-ID-WRITE", repairError));
            ValidateProjectBindings(result);
            ValidateProjectBuildScenes(result);
            if (!result.HasErrors && updateDatabase) ScenarioDatabaseUpdater.UpdateDatabase(result);
            if (!updateDatabase) ValidateGeneratedDatabase(result);
            return result;
        }

        internal static void WriteDiagnosticSummary(ScenarioValidationResult result, string path)
        {
            result.SortDiagnostics();
            string databasePath = ScenarioEngineSettings.instance.ScenarioDatabasePath;
            string hash = null;
            if (File.Exists(databasePath))
            {
                using SHA256 sha = SHA256.Create();
                hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(databasePath))).Replace("-", "");
            }
            string json = JsonConvert.SerializeObject(new
            {
                formatVersion = 1,
                unityVersion = Application.unityVersion,
                passed = !result.HasErrors,
                databasePath,
                databaseHash = hash,
                textScenarios = result.TextScenarios.Count,
                assetScenarios = result.SoScenarios.Count,
                diagnostics = result.Diagnostics,
            }, Formatting.Indented, new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeNonAscii });
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, json.Replace("\r\n", "\n"), new UTF8Encoding(false));
        }

        internal static void ValidatePlayerWiring(ScenarioValidationResult result)
        {
            ValidateProjectBindings(result);
            ValidateProjectBuildScenes(result);
            ValidateGeneratedDatabase(result);
        }

        private static void ValidateGeneratedDatabase(ScenarioValidationResult result)
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(settings.ScenarioDatabasePath);
            if (database == null) return;

            if (EditorUtility.IsDirty(database))
                AddBuildDiagnostic(result, "SCN-DATABASE-UNSAVED",
                    "The scenario database has unsaved changes, so the build would not include them. Save the project or run Validate All Scenarios.",
                    settings.ScenarioDatabasePath);
            if (!database.HasIdentity)
                AddBuildDiagnostic(result, "SCN-DATABASE-IDENTITY",
                    "The scenario database has no identity yet, so saves can't be captured or restored. Run Validate All Scenarios to give it one.",
                    settings.ScenarioDatabasePath);
            if (!ScenarioDatabaseUpdater.MatchesCatalog(database, result))
                AddBuildDiagnostic(result, "SCN-DATABASE-STALE",
                    "Generated scenario lookup does not match the saved scenarios and verified line IDs. Let imports finish, then refresh or run Validate All Scenarios.",
                    settings.ScenarioDatabasePath);
        }

        private static void AddBuildDiagnostic(ScenarioValidationResult result, string code, string message,
            string assetPath)
        {
            if (result.Diagnostics.Exists(item => item.Code == code && item.AssetPath == assetPath)) return;
            result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, code, message, assetPath));
        }

        private static void LogDiagnostics(ScenarioValidationResult result)
        {
            for (int i = 0; i < result.Diagnostics.Count; i++)
            {
                ScenarioDiagnostic diagnostic = result.Diagnostics[i];
                if (diagnostic.Severity == ScenarioDiagnosticSeverity.Error)
                    Debug.LogError($"[ScenarioValidation] {diagnostic}");
                else
                    Debug.LogWarning($"[ScenarioValidation] {diagnostic}");
            }
        }

        private static string FormatFailure(ScenarioValidationResult result)
        {
            List<string> lines = new List<string>(result.Diagnostics.Count + 1) { "Narrative validation failed:" };
            for (int i = 0; i < result.Diagnostics.Count; i++) lines.Add(result.Diagnostics[i].ToString());
            return string.Join("\n", lines);
        }
    }
}