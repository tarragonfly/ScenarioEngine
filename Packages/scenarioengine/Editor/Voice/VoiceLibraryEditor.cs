using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomEditor(typeof(VoiceLibrary))]
    internal sealed class VoiceLibraryEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            VisualElement root = new VisualElement();
            root.Add(new Button(RebuildFromFolder)
            {
                text = "Rebuild from Voice Folder",
                tooltip = "Lists every clip under the voice folder and its subfolders, keyed by file name. Entries with the same key and clip keep their linked text.",
            });
            InspectorElement.FillDefaultInspector(root, serializedObject, this);
            return root;
        }

        private void RebuildFromFolder()
        {
            VoiceLibrary library = (VoiceLibrary)target;
            VoiceLibraryFolder.RebuildFromFolder(library);
            serializedObject.Update();
        }
    }
}
