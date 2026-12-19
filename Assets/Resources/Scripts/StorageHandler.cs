using System;
using UnityEngine;
using System.IO;
using System.Collections.Generic;
using AmblyoBye.Core;
public class StorageHandler
{
    private sealed class DataRoots
    {
        public string Movies;
        public string Settings;
        public string Stats;
    }

    // Application paths are main-thread only. They are resolved once, before the first scene loads, so that
    // background code can use the cached strings.
    private static volatile DataRoots _roots;

    private static bool _isDirectoryTreeReady;
    private static bool _isDirectoryFailureLogged;

    // Canonical absolute paths without a trailing separator.
    public static string MoviesRoot => Roots.Movies;

    public static string SettingsRoot => Roots.Settings;

    public static string StatsRoot => Roots.Stats;

    private static DataRoots Roots
    {
        get
        {
            if (_roots == null)
            {
                ResolveRoots();
            }

            return _roots;
        }
    }

    public static void InitDirectoryTree()
    {
        if (_isDirectoryTreeReady)
        {
            return;
        }

        bool isReady = true;
        foreach (TypeSafeDir typeSafeDir in TypeSafeDir.getAllDirs())
        {
            string dirAbsPath = ResolveDataDirectoryPath(typeSafeDir);
            try
            {
                Directory.CreateDirectory(dirAbsPath);
            }
            catch (Exception ex)
            {
                isReady = false;
                if (!_isDirectoryFailureLogged)
                {
                    _isDirectoryFailureLogged = true;
                    Debug.LogError($"[StorageHandler] Could not create the data directory '{dirAbsPath}': {ex.Message}");
                }
            }
        }

        _isDirectoryTreeReady = isReady;
    }

    public static List<string> GetFilePathsFromDir(TypeSafeDir dirName)
    {
        List<string> filePathList = new List<string>();
        string dirAbsPath = ResolveDataDirectoryPath(dirName);
        try
        {
            if (Directory.Exists(dirAbsPath))
            {
                string[] allfiles = Directory.GetFiles(dirAbsPath, "*.*", SearchOption.AllDirectories);
                filePathList.AddRange(allfiles);
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"[StorageHandler] Could not list '{dirAbsPath}': {ex.Message}");
        }
        return filePathList;
    }

    public static List<string> GetFileNamesFromDir(TypeSafeDir dirName)
    {
        List<string> filePathsList = GetFilePathsFromDir(dirName);
        List<string> fileNamesList = new List<string>();
        foreach (string filePath in filePathsList)
        {
            fileNamesList.Add(Path.GetFileName(filePath));
        }

        return fileNamesList;
    }

    // Returns the canonical absolute path of a data directory (Movies/Settings/Stats) for the current platform.
    public static string ResolveDataDirectoryPath(TypeSafeDir dirName)
    {
        switch (dirName.Value)
        {
            case "Movies": return MoviesRoot;
            case "Settings": return SettingsRoot;
            default: return StatsRoot;
        }
    }


    // returns tuple <bool, string> -> isFile, content
    public static Tuple<bool, string> ReadFile(TypeSafeDir dirName, string filename)
    {
        InitDirectoryTree();
        string filePath = Path.Join(ResolveDataDirectoryPath(dirName), filename);
        bool isFile = AtomicFile.TryReadAllText(filePath, out string fileContent);
        return new Tuple<bool, string>(isFile, isFile ? fileContent : "");
    }

    public static void WriteFile(TypeSafeDir dirName, string filename, string content)
    {
        InitDirectoryTree();
        AtomicFile.WriteAllText(Path.Join(ResolveDataDirectoryPath(dirName), filename), content);
    }

    // Deletes the one file with exactly this name, in the directory or below it. A path relative to the directory
    // ("S01/01.mp4") works too. If several files share the name nothing is deleted: guessing could remove the wrong one.
    public static bool DeleteFileFromDir(TypeSafeDir dirName, string filename)
    {
        if (string.IsNullOrWhiteSpace(filename))
        {
            return false;
        }

        string dirAbsPath = ResolveDataDirectoryPath(dirName);
        string relativePath = filename.Replace('/', Path.DirectorySeparatorChar);
        bool hasDirectory = relativePath.IndexOf(Path.DirectorySeparatorChar) >= 0;
        string match = null;

        foreach (string filepath in GetFilePathsFromDir(dirName))
        {
            string candidate = hasDirectory ? filepath.Substring(dirAbsPath.Length + 1) : Path.GetFileName(filepath);
            if (!string.Equals(candidate, relativePath, StringComparison.Ordinal))
            {
                continue;
            }

            if (match != null)
            {
                Debug.LogError($"[StorageHandler] Nothing was deleted: several files are named '{filename}'.");
                return false;
            }

            match = filepath;
        }

        if (match == null)
        {
            return false;
        }

        try
        {
            File.Delete(match);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"[StorageHandler] Could not delete '{match}': {ex.Message}");
            return false;
        }
    }

    // Main thread only.
    internal static void ResolveRoots()
    {
        _isDirectoryTreeReady = false;
        _isDirectoryFailureLogged = false;
        _roots = new DataRoots
        {
            Movies = ResolveCanonicalPath(TypeSafeDir.Movies),
            Settings = ResolveCanonicalPath(TypeSafeDir.Settings),
            Stats = ResolveCanonicalPath(TypeSafeDir.Stats),
        };
    }

    private static string ResolveCanonicalPath(TypeSafeDir dirName)
    {
#if UNITY_STANDALONE_WIN
        // Windows builds keep Movies/Settings next to the .exe, so the install stays
        // self-contained and portable instead of relying on the OS-managed AppData path.
        string executableDirectory = Path.GetDirectoryName(Application.dataPath);
        string dirPath = Path.Combine(executableDirectory, dirName.ToString());
#else
        string dirPath = Application.persistentDataPath + "/../" + dirName;
#endif
        return Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}

// Typesafe directories
public class TypeSafeDir
{
    private TypeSafeDir(string value) { Value = value; }

    public string Value { get; private set; }

    public static TypeSafeDir Movies { get { return new TypeSafeDir("Movies"); } }

    public static TypeSafeDir Settings { get { return new TypeSafeDir("Settings"); } }

    public static TypeSafeDir Stats { get { return new TypeSafeDir("Stats"); } }

    public static List<TypeSafeDir> getAllDirs()
    {
        return new List<TypeSafeDir>() { Movies, Settings, Stats };
    }
    public override string ToString()
    {
        return Value;
    }
}
