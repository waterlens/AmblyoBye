using System;
using UnityEngine;

namespace AmblyoBye.Core
{
    internal static class JsonFile
    {
        // False means "start from defaults": the file is missing, unreadable or damaged. In the last two cases the
        // next save keeps the old file under another name.
        public static bool TryLoad<T>(string fullPath, out T document) where T : class
        {
            document = null;
            if (!AtomicFile.TryReadAllText(fullPath, out string json))
            {
                return false;
            }

            try
            {
                document = JsonUtility.FromJson<T>(json);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[JsonFile] '{fullPath}' is damaged: {exception.Message}");
            }

            if (document == null)
            {
                AtomicFile.KeepExistingFile(fullPath);
            }

            return document != null;
        }
    }
}
