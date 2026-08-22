using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

public static class BundledMovieInstaller
{
    private const string BundledMovieDirectoryName = "DefaultMovies";

    private static readonly string[] BundledMovieFileNames =
    {
        "Hyouka_OP1_NCOP.mp4",
    };

    public static IEnumerator InstallMissingMovies()
    {
        StorageHandler.InitDirectoryTree();
        string destinationDirectory = StorageHandler.ResolveDataDirectoryPath(TypeSafeDir.Movies);

        foreach (string fileName in BundledMovieFileNames)
        {
            string destinationPath = Path.Combine(destinationDirectory, fileName);
            if (File.Exists(destinationPath))
            {
                continue;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            string sourceUri = $"{Application.streamingAssetsPath.TrimEnd('/')}/{BundledMovieDirectoryName}/{fileName}";
            yield return CopyAndroidStreamingAsset(sourceUri, destinationPath);
#else
            string sourcePath = Path.Combine(Application.streamingAssetsPath, BundledMovieDirectoryName, fileName);
            TryCopyLocalFile(sourcePath, destinationPath);
#endif
        }

        yield break;
    }

    private static void TryCopyLocalFile(string sourcePath, string destinationPath)
    {
        try
        {
            File.Copy(sourcePath, destinationPath, false);
            Debug.Log($"Installed bundled movie: {Path.GetFileName(destinationPath)}");
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to install bundled movie from '{sourcePath}': {exception.Message}");
        }
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private static IEnumerator CopyAndroidStreamingAsset(string sourceUri, string destinationPath)
    {
        string temporaryPath = destinationPath + ".tmp";

        try
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to prepare bundled movie destination '{destinationPath}': {exception.Message}");
            yield break;
        }

        var downloadHandler = new DownloadHandlerFile(temporaryPath)
        {
            removeFileOnAbort = true,
        };

        using (var request = new UnityWebRequest(sourceUri, "GET", downloadHandler, null))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"Failed to read bundled movie '{sourceUri}': {request.error}");
                yield break;
            }
        }

        try
        {
            if (File.Exists(destinationPath))
            {
                File.Delete(temporaryPath);
                yield break;
            }

            File.Move(temporaryPath, destinationPath);
            Debug.Log($"Installed bundled movie: {Path.GetFileName(destinationPath)}");
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to finish installing bundled movie '{destinationPath}': {exception.Message}");
        }
    }
#endif
}
