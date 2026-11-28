using System;
using System.IO;
using System.Text;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Narrow file boundary for .scn text assets. Tests substitute a fake store
    /// to exercise move, rename, delete, recreate, and I/O or import failure paths.
    /// </summary>
    internal class ScenarioTextFileStore
    {
        private static ScenarioTextFileStore s_current = new ScenarioTextFileStore();

        public static ScenarioTextFileStore Current
        {
            get => s_current;
            set => s_current = value ?? new ScenarioTextFileStore();
        }

        public virtual string ResolvePath(string assetGuid)
        {
            if (string.IsNullOrEmpty(assetGuid)) return string.Empty;
            return AssetDatabase.GUIDToAssetPath(assetGuid) ?? string.Empty;
        }

        public virtual string GetGuid(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return string.Empty;
            return AssetDatabase.AssetPathToGUID(assetPath) ?? string.Empty;
        }

        public virtual bool FileExists(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        public virtual string ReadText(string path)
        {
            return File.ReadAllText(path);
        }

        public virtual void WriteTextAtomic(string path, string text)
        {
            WriteBytesAtomic(path, new UTF8Encoding(false).GetBytes(text ?? string.Empty));
        }

        public virtual void WriteBytesAtomic(string path, byte[] bytes)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("A scenario path is required.", nameof(path));

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            // Trailing '~' keeps the sibling temporary file invisible to the Unity importer.
            string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp~";
            string backupPath = tempPath + ".bak~";
            try
            {
                using (FileStream stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                // A non-null backup avoids Mono/Windows failures on repeated replacements.
                if (File.Exists(path)) File.Replace(tempPath, path, backupPath);
                else File.Move(tempPath, path);
                if (File.Exists(backupPath)) File.Delete(backupPath);
            }
            catch (Exception exception)
            {
                throw new IOException("Could not replace '" + path + "': " + exception.Message +
                    (File.Exists(backupPath) ? " Original backup retained at " + backupPath : string.Empty), exception);
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }

        public virtual void ImportAsset(string assetPath)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        public virtual void MoveAsset(string oldPath, string newPath)
        {
            string error = AssetDatabase.MoveAsset(oldPath, newPath);
            if (!string.IsNullOrEmpty(error)) throw new IOException(error);
        }

        public virtual void SaveAsset(UnityEngine.Object asset)
        {
            AssetDatabase.SaveAssetIfDirty(asset);
            if (EditorUtility.IsDirty(asset)) throw new IOException("Asset was not saved: " + AssetDatabase.GetAssetPath(asset));
        }
    }
}