using System;
using System.Xml.Serialization;
using UnityEngine;
using System.IO;
using AmblyoBye.Core;
public class SettingsHandler
{
    // Building an XmlSerializer reflects over the whole type, which is far too slow to repeat for every save.
    private static class SerializerCache<T> where T : struct
    {
        public static readonly XmlSerializer Serializer = new XmlSerializer(typeof(T));
    }

    public static void StoreSettings<T>(string filename, T objectData) where T : struct
    {
        StorageHandler.WriteFile(TypeSafeDir.Settings, filename, Serialize(objectData));
    }

    public static bool RestoreSettings<T>(string filename, ref T objectData) where T : struct
    {
        Tuple<bool, string> fileData = StorageHandler.ReadFile(TypeSafeDir.Settings, filename);
        if (!fileData.Item1)
        {
            return false;
        }

        try
        {
            using (StringReader reader = new StringReader(fileData.Item2))
            {
                objectData = (T)SerializerCache<T>.Serializer.Deserialize(reader);
            }
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SettingsHandler] '{filename}' is damaged and will be kept: {ex.Message}");
            AtomicFile.KeepExistingFile(GetSettingsPath(filename));
            return false;
        }
    }

    // The StringWriter makes the header say utf-16 although the file is stored as UTF-8. Every app version has
    // written and read it that way, so it must stay like this.
    internal static string Serialize<T>(T objectData) where T : struct
    {
        using (StringWriter writer = new StringWriter())
        {
            SerializerCache<T>.Serializer.Serialize(writer, objectData);
            return writer.ToString();
        }
    }

    internal static string GetSettingsPath(string filename)
    {
        return Path.Join(StorageHandler.SettingsRoot, filename);
    }
}
