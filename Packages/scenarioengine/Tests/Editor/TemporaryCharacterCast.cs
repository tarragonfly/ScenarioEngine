using System;

using UnityEditor;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    internal sealed class TemporaryCharacterCast : IDisposable
    {
        private readonly string _settings;
        private readonly string _folderPath;

        public CharacterCast Cast { get; }

        public TemporaryCharacterCast()
        {
            _settings = EditorJsonUtility.ToJson(ScenarioEngineSettings.instance);
            string folderName = "CharactersTest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            AssetDatabase.CreateFolder("Assets", folderName);
            _folderPath = "Assets/" + folderName;
            Cast = ScriptableObject.CreateInstance<CharacterCast>();
            string castPath = _folderPath + "/Characters.asset";
            AssetDatabase.CreateAsset(Cast, castPath);
            ScenarioEngineSettings.instance.CharactersAssetPath = castPath;
        }

        public GameObject SaveLookPrefab<TLook>(string name) where TLook : CharacterLook
        {
            GameObject lookObject = new GameObject(name);
            try
            {
                lookObject.AddComponent<TLook>();
                return PrefabUtility.SaveAsPrefabAsset(lookObject, $"{_folderPath}/{name}.prefab");
            }
            finally
            {
                Object.DestroyImmediate(lookObject);
            }
        }

        public void Dispose()
        {
            EditorJsonUtility.FromJsonOverwrite(_settings, ScenarioEngineSettings.instance);
            AssetDatabase.DeleteAsset(_folderPath);
        }
    }
}