using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AmblyoBye.Core;
using UnityEngine;
using UnityEngine.Networking;

public static class BundledMovieInstaller
{
    private const string BundledMovieDirectoryName = "DefaultMovies";

    private static readonly string[] BundledMovieFileNames =
    {
        "Hyouka_OP1_NCOP.mp4",
    };

    // Installs each sample once. From then on a sample that the user deletes stays deleted. onInstalled gets the full
    // path of every new file.
    public static IEnumerator InstallMissingMovies(Action<string> onInstalled = null)
    {
        AppSettingsStore settings = AppSettingsStore.Shared;
        if (settings.BundledMoviesInstalled)
        {
            yield break;
        }

        StorageHandler.InitDirectoryTree();
        string sourceDirectory = $"{Application.streamingAssetsPath.TrimEnd('/')}/{BundledMovieDirectoryName}";
        var installedPaths = new List<string>();
        bool isComplete = true;

        foreach (string fileName in BundledMovieFileNames)
        {
            string destinationPath = Path.Combine(StorageHandler.MoviesRoot, fileName);
            string partialPath = GetPartialPath(destinationPath);

            // Leftovers of an interrupted copy; the ".tmp" name was used by app versions up to 1.4.
            TryDelete(partialPath);
            TryDelete(destinationPath + ".tmp");

            if (File.Exists(destinationPath))
            {
                continue;
            }

            yield return CopyToPartialFile($"{sourceDirectory}/{fileName}", partialPath);

            if (TryPublish(partialPath, destinationPath))
            {
                installedPaths.Add(destinationPath);
            }
            else
            {
                isComplete = false;
            }
        }

        if (isComplete)
        {
            // Must be on disk before the sample shows up in the library, where it can be deleted.
            settings.BundledMoviesInstalled = true;
            settings.FlushNow();
        }

        foreach (string installedPath in installedPaths)
        {
            onInstalled?.Invoke(installedPath);
        }
    }

    // Hidden and without a movie extension, so that an unfinished copy can never be listed or played.
    internal static string GetPartialPath(string destinationPath)
    {
        return Path.Combine(Path.GetDirectoryName(destinationPath), $".{Path.GetFileName(destinationPath)}.partial");
    }

    // Leaves either the complete file or nothing at partialPath. The copy itself never runs on the main thread.
    internal static IEnumerator CopyToPartialFile(string source, string partialPath)
    {
        // On Android the samples are inside the APK (jar:file://...), where only UnityWebRequest can read them.
        return source.Contains("://")
            ? CopyWithWebRequest(source, partialPath)
            : CopyOnWorker(source, partialPath);
    }

    private static IEnumerator CopyWithWebRequest(string sourceUri, string partialPath)
    {
        var downloadHandler = new DownloadHandlerFile(partialPath)
        {
            removeFileOnAbort = true,
        };

        string error = null;
        long expectedBytes;
        using (var request = new UnityWebRequest(sourceUri, UnityWebRequest.kHttpVerbGET, downloadHandler, null))
        {
            yield return request.SendWebRequest();

            expectedBytes = (long)request.downloadedBytes;
            if (request.result != UnityWebRequest.Result.Success)
            {
                error = request.error ?? request.result.ToString();
            }
        }

        // Only now, after the request was disposed, is the file certainly closed.
        error ??= GetLengthError(partialPath, expectedBytes);
        if (error != null)
        {
            TryDelete(partialPath);
            Debug.LogError($"[BundledMovieInstaller] Failed to read bundled movie '{sourceUri}': {error}");
        }
    }

    private static IEnumerator CopyOnWorker(string sourcePath, string partialPath)
    {
        Task copy = Task.Run(() => File.Copy(sourcePath, partialPath, true));
        while (!copy.IsCompleted)
        {
            yield return null;
        }

        if (copy.IsFaulted)
        {
            TryDelete(partialPath);
            Debug.LogError($"[BundledMovieInstaller] Failed to copy bundled movie '{sourcePath}': {copy.Exception.GetBaseException().Message}");
        }
    }

    private static bool TryPublish(string partialPath, string destinationPath)
    {
        try
        {
            if (File.Exists(partialPath))
            {
                File.Move(partialPath, destinationPath);
                Debug.Log($"[BundledMovieInstaller] Installed bundled movie: {Path.GetFileName(destinationPath)}");
                return true;
            }
        }
        catch (Exception exception)
        {
            TryDelete(partialPath);
            Debug.LogError($"[BundledMovieInstaller] Failed to finish installing bundled movie '{destinationPath}': {exception.Message}");
        }

        return false;
    }

    private static string GetLengthError(string path, long expectedBytes)
    {
        var file = new FileInfo(path);
        long actualBytes = file.Exists ? file.Length : 0;
        return actualBytes > 0 && actualBytes == expectedBytes ? null : $"only {actualBytes} of {expectedBytes} bytes were written";
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[BundledMovieInstaller] Could not delete the unfinished copy '{path}': {exception.Message}");
        }
    }
}
