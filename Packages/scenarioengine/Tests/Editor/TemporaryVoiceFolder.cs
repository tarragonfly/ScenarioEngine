using System;
using System.IO;
using System.Text;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor.Tests
{
    internal sealed class TemporaryVoiceFolder : IDisposable
    {
        public string FolderPath { get; }

        public TemporaryVoiceFolder()
        {
            string folderName = "VoiceTest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            AssetDatabase.CreateFolder("Assets", folderName);
            FolderPath = "Assets/" + folderName;
        }

        public AudioClip AddClip(string relativePath, float seconds = 0.05f)
        {
            string assetPath = FolderPath + "/" + relativePath;
            CreateAssetFolders(Path.GetDirectoryName(assetPath).Replace('\\', '/'));
            File.WriteAllBytes(assetPath, SilentWav(seconds));
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip == null) throw new InvalidOperationException($"The test clip at '{assetPath}' did not import.");
            return clip;
        }

        private static void CreateAssetFolders(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            CreateAssetFolders(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        public void Dispose() => AssetDatabase.DeleteAsset(FolderPath);

        private static byte[] SilentWav(float seconds)
        {
            const int SampleRate = 8000;
            int sampleCount = Mathf.Max(1, Mathf.RoundToInt(seconds * SampleRate));
            int dataSize = sampleCount * 2;
            using MemoryStream stream = new MemoryStream();
            using BinaryWriter writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataSize);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(SampleRate);
            writer.Write(SampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataSize);
            writer.Write(new byte[dataSize]);
            writer.Flush();
            return stream.ToArray();
        }
    }
}
