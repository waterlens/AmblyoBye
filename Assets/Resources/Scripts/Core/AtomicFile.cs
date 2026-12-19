using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace AmblyoBye.Core
{
    // Whole-file text I/O for data that must survive a crash, a full disk or a killed process: a write either
    // completes or leaves the previous file untouched. Works on any thread, so it only takes absolute paths.
    public static class AtomicFile
    {
        // Never read back: after a crash it may hold half a file.
        private const string TempSuffix = ".writing";
        private const int TempNameCount = 4;

        // The previous version, while ReplaceInSteps is at work.
        private const string ReplacedSuffix = ".replaced";

        // App versions up to 1.4 finished this file, deleted the original and only then renamed it into place.
        private const string LegacyTempSuffix = ".tmp";

        private const int ReadAttempts = 3;
        private const int ReadRetryDelayMs = 20;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        // Deliberately never reset: a write that outlives an Editor play session must still lose against newer ones.
        private static readonly Dictionary<string, Gate> Gates = new Dictionary<string, Gate>(StringComparer.Ordinal);
        private static long _lastOrder;

        internal enum ReadResult
        {
            Ok = 0,
            Missing = 1,
            Failed = 2,
        }

        // Per-path state, guarded by a lock on the instance. The lock is held for the final rename only, so a
        // writer that is stuck on slow storage never blocks a newer one.
        private sealed class Gate
        {
            public long CommittedOrder;
            public int TempNamesInUse;
            public bool KeepExistingFile;
            public bool ReadFailureLogged;
            public bool WriteFailureLogged;
        }

        public static bool WriteAllText(string fullPath, string content)
        {
            return TryWrite(fullPath, content, NextOrder());
        }

        public static bool TryReadAllText(string fullPath, out string content)
        {
            return Read(fullPath, out content) == ReadResult.Ok;
        }

        // To be called at the moment the content is captured: a write never replaces content captured after its own.
        internal static long NextOrder()
        {
            return Interlocked.Increment(ref _lastOrder);
        }

        // True when this content, or content captured later, is on disk.
        internal static bool TryWrite(string fullPath, string content, long order)
        {
            Gate gate = null;
            int tempIndex = -1;
            string tempPath = null;

            try
            {
                if (content == null)
                {
                    throw new ArgumentNullException(nameof(content));
                }

                gate = GetGate(fullPath);
                tempIndex = ReserveTempName(gate);
                tempPath = GetTempPath(fullPath, tempIndex);

                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                WriteToDisk(tempPath, content);

                lock (gate)
                {
                    if (order > gate.CommittedOrder)
                    {
                        Commit(gate, tempPath, fullPath);
                        gate.CommittedOrder = order;
                    }
                    else
                    {
                        File.Delete(tempPath);
                    }

                    gate.WriteFailureLogged = false;
                }

                return true;
            }
            catch (Exception exception)
            {
                TryDelete(tempPath);
                LogWriteFailure(gate, fullPath, exception);
                return false;
            }
            finally
            {
                ReleaseTempName(gate, tempIndex);
            }
        }

        internal static ReadResult Read(string fullPath, out string content)
        {
            content = null;

            try
            {
                Gate gate = GetGate(fullPath);
                lock (gate)
                {
                    if (!File.Exists(fullPath))
                    {
                        if (!TryRecoverInterruptedReplace(fullPath))
                        {
                            return ReadResult.Missing;
                        }
                    }
                    else if (gate.TempNamesInUse == 0)
                    {
                        DeleteLeftovers(fullPath);
                    }

                    content = ReadWithRetry(fullPath);
                    gate.KeepExistingFile = false;
                    gate.ReadFailureLogged = false;
                }

                return ReadResult.Ok;
            }
            catch (Exception exception)
            {
                KeepExistingFile(fullPath);
                LogReadFailure(fullPath, exception);
                return ReadResult.Failed;
            }
        }

        // For a file that exists but cannot be used: the next write moves it aside instead of replacing it.
        internal static void KeepExistingFile(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                return;
            }

            Gate gate = GetGate(fullPath);
            lock (gate)
            {
                gate.KeepExistingFile = true;
            }
        }

        private static Gate GetGate(string fullPath)
        {
            lock (Gates)
            {
                if (!Gates.TryGetValue(fullPath, out Gate gate))
                {
                    gate = new Gate();
                    Gates.Add(fullPath, gate);
                }

                return gate;
            }
        }

        // Few fixed names instead of random ones, so that interrupted writes cannot pile up files. One background write
        // plus one flush need two; whoever finds all of them taken waits for its turn.
        private static int ReserveTempName(Gate gate)
        {
            lock (gate)
            {
                while (true)
                {
                    for (int index = 0; index < TempNameCount; index++)
                    {
                        if ((gate.TempNamesInUse & (1 << index)) == 0)
                        {
                            gate.TempNamesInUse |= 1 << index;
                            return index;
                        }
                    }

                    Monitor.Wait(gate);
                }
            }
        }

        private static void ReleaseTempName(Gate gate, int index)
        {
            if (gate == null || index < 0)
            {
                return;
            }

            lock (gate)
            {
                gate.TempNamesInUse &= ~(1 << index);
                Monitor.Pulse(gate);
            }
        }

        private static string GetTempPath(string fullPath, int index)
        {
            return index == 0 ? fullPath + TempSuffix : fullPath + TempSuffix + index;
        }

        private static void WriteToDisk(string path, string content)
        {
            byte[] bytes = Utf8NoBom.GetBytes(content);

            // The minimal buffer makes the stream pass the array straight to the OS.
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1))
            {
                stream.Write(bytes, 0, bytes.Length);

                // Without fsync a power cut could keep the rename but lose the data behind it.
                stream.Flush(true);
                if (stream.Length != bytes.Length)
                {
                    throw new IOException($"Only {stream.Length} of {bytes.Length} bytes were written.");
                }
            }
        }

        private static void Commit(Gate gate, string tempPath, string fullPath)
        {
            if (gate.KeepExistingFile && File.Exists(fullPath))
            {
                string keptPath = $"{fullPath}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(fullPath, keptPath);
                Debug.LogWarning($"[AtomicFile] Kept the unreadable file as '{keptPath}'.");
            }

            gate.KeepExistingFile = false;

            if (!File.Exists(fullPath))
            {
                File.Move(tempPath, fullPath);
                return;
            }

            try
            {
                // A single rename() on Android: the path always holds either the old or the new file.
                File.Replace(tempPath, fullPath, null, true);
            }
            catch (Exception)
            {
                ReplaceInSteps(tempPath, fullPath);
            }
        }

        // For volumes that cannot replace a file in place (exFAT sticks, network shares). At every step the old or
        // the new version is complete on disk under a name that TryRecoverInterruptedReplace knows.
        private static void ReplaceInSteps(string tempPath, string fullPath)
        {
            string replacedPath = fullPath + ReplacedSuffix;
            if (File.Exists(fullPath))
            {
                File.Delete(replacedPath);
                File.Move(fullPath, replacedPath);
            }

            try
            {
                File.Move(tempPath, fullPath);
            }
            catch (Exception)
            {
                if (File.Exists(replacedPath) && !File.Exists(fullPath))
                {
                    File.Move(replacedPath, fullPath);
                }

                throw;
            }

            TryDelete(replacedPath);
        }

        private static bool TryRecoverInterruptedReplace(string fullPath)
        {
            return TryPromote(fullPath + ReplacedSuffix, fullPath)
                || TryPromote(fullPath + LegacyTempSuffix, fullPath);
        }

        private static bool TryPromote(string candidatePath, string fullPath)
        {
            var candidate = new FileInfo(candidatePath);
            if (!candidate.Exists || candidate.Length == 0)
            {
                return false;
            }

            File.Move(candidatePath, fullPath);
            Debug.LogWarning($"[AtomicFile] Recovered '{fullPath}' from an interrupted write.");
            return true;
        }

        private static void DeleteLeftovers(string fullPath)
        {
            TryDelete(fullPath + ReplacedSuffix);
            TryDelete(fullPath + LegacyTempSuffix);
            for (int index = 0; index < TempNameCount; index++)
            {
                TryDelete(GetTempPath(fullPath, index));
            }
        }

        // Virus scanners and backup tools on Windows hold new files open for a moment.
        private static string ReadWithRetry(string fullPath)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return File.ReadAllText(fullPath);
                }
                catch (IOException) when (attempt < ReadAttempts)
                {
                    Thread.Sleep(ReadRetryDelayMs);
                }
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // A leftover is harmless: the next write to the same file reuses or removes it.
            }
        }

        // Both log once per failure streak, because callers keep retrying for as long as the problem lasts.
        private static void LogReadFailure(string fullPath, Exception exception)
        {
            if (!string.IsNullOrEmpty(fullPath))
            {
                Gate gate = GetGate(fullPath);
                lock (gate)
                {
                    if (gate.ReadFailureLogged)
                    {
                        return;
                    }

                    gate.ReadFailureLogged = true;
                }
            }

            Debug.LogError($"[AtomicFile] Could not read '{fullPath}': {exception.Message}");
        }

        private static void LogWriteFailure(Gate gate, string fullPath, Exception exception)
        {
            if (gate != null)
            {
                lock (gate)
                {
                    if (gate.WriteFailureLogged)
                    {
                        return;
                    }

                    gate.WriteFailureLogged = true;
                }
            }

            Debug.LogError($"[AtomicFile] Could not write '{fullPath}', the previous version is kept: {exception.Message}");
        }
    }
}
