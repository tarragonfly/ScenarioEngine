using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Skip)]
    public class CommandSetGameObject : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.ReplayState;
        public GameObject Target;
        public string TargetName;
        public bool IsActive;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryGetTarget(scenarioRunner, out GameObject target)) return UniTask.CompletedTask;

            try
            {
                target.SetActive(IsActive);
                if (target == null || target.activeSelf != IsActive) Fail($"Could not set GameObject '{TargetName}' active={IsActive}.");
            }
            catch (Exception exception)
            {
                string targetName = target != null ? target.name : TargetName;
                Fail($"Could not set GameObject '{targetName}' active={IsActive}: {exception.Message}");
            }

            return UniTask.CompletedTask;
        }

        private bool TryGetTarget(ScenarioRunner scenarioRunner, out GameObject target)
        {
            if (Target != null)
            {
                target = Target;
                return true;
            }

            if (string.IsNullOrWhiteSpace(TargetName))
            {
                target = null;
                Fail("A Target reference or TargetName is required.");
                return false;
            }

            Scene scene = scenarioRunner != null
                ? scenarioRunner.gameObject.scene
                : SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                target = null;
                Fail($"Cannot resolve GameObject '{TargetName}' without a loaded scenario scene.");
                return false;
            }

            target = null;
            int matchCount = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                FindNamedTargets(roots[i].transform, ref target, ref matchCount);
            }

            if (matchCount == 0)
            {
                Fail($"GameObject named '{TargetName}' was not found in the scenario scene.");
                return false;
            }

            if (matchCount > 1)
            {
                target = null;
                Fail($"GameObject name '{TargetName}' is ambiguous in the scenario scene; assign Target directly.");
                return false;
            }

            if (!target.activeInHierarchy && IsActive)
            {
                target = null;
                Fail($"Cannot activate inactive GameObject '{TargetName}' by name; assign Target directly.");
                return false;
            }

            return true;
        }

        private void FindNamedTargets(Transform current, ref GameObject target, ref int matchCount)
        {
            if (string.Equals(current.name, TargetName, StringComparison.Ordinal))
            {
                matchCount++;
                if (matchCount == 1) target = current.gameObject;
            }

            for (int i = 0; i < current.childCount; i++)
            {
                FindNamedTargets(current.GetChild(i), ref target, ref matchCount);
            }
        }

        public override string ToString() => $"Set GameObject {(Target != null ? Target.name : TargetName)} {IsActive}";
    }
}