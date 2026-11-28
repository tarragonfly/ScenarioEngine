using UnityEngine;

namespace ScenarioEngine.Samples.BasicDialogue
{
    public sealed class BackgroundTint : MonoBehaviour
    {
        [SerializeField] private Camera _camera;

        public bool TrySetColor(string colorName)
        {
            if (_camera == null || !ColorUtility.TryParseHtmlString(colorName, out Color color)) return false;
            _camera.backgroundColor = color;
            return true;
        }
    }
}