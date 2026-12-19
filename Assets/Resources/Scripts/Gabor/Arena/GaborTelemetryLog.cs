using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace AmblyoBye.Gabor
{
    // Appends one line per block to a file, in the background and in order. Whatever goes wrong here, the training never
    // hears of it.
    internal sealed class GaborTelemetryLog
    {
        public const string FileName = "gabor_telemetry.jsonl";

        private const string PreviousExtension = ".prev.jsonl";
        private const long LargestBytes = 4L * 1024 * 1024;
        private const int ChunkBytes = 4096;
        private const int LongestWaitMs = 500;
        private const byte LineFeed = (byte)'\n';

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        // One queue for all, because a scene that is loaded again writes to the same file.
        private static Task _writing = Task.CompletedTask;

        private readonly string _path;
        private readonly string _previousPath;
        private int _failures;

        public GaborTelemetryLog(string fullPath)
        {
            _path = fullPath;
            _previousPath = Path.ChangeExtension(fullPath, PreviousExtension);
        }

        // Main thread only, like Flush.
        public void Append(GaborTelemetryBlock block)
        {
            _writing = _writing.ContinueWith(_ => Write(block), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        // Waits for what is being written, but not for ever.
        public void Flush()
        {
            _writing.Wait(LongestWaitMs);
        }

        // Only the first one: a full disk stays full. Any thread.
        public void Report(Exception exception)
        {
            if (Interlocked.Increment(ref _failures) == 1)
            {
                Debug.LogWarning("[GaborTelemetry] The trials are not logged: " + exception.Message);
            }
        }

        private void Write(GaborTelemetryBlock block)
        {
            try
            {
                byte[] line = Utf8NoBom.GetBytes(GaborTelemetryLine.Create(block) + "\n");
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                MakeRoom(line.Length);
                using (var file = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
                {
                    long end = FindEnd(file);
                    if (end < file.Length)
                    {
                        file.SetLength(end);
                    }

                    file.Position = end;
                    file.Write(line, 0, line.Length);
                    file.Flush(true);
                }
            }
            catch (Exception exception)
            {
                Report(exception);
            }
        }

        private void MakeRoom(int bytes)
        {
            var file = new FileInfo(_path);
            if (file.Exists && file.Length + bytes > LargestBytes)
            {
                File.Delete(_previousPath);
                File.Move(_path, _previousPath);
            }
        }

        // Behind the last complete line. If the app has died while writing, half a line follows, which nobody could read.
        private static long FindEnd(FileStream file)
        {
            var chunk = new byte[ChunkBytes];
            long end = file.Length;
            while (end > 0)
            {
                int count = (int)Math.Min(end, ChunkBytes);
                file.Position = end - count;
                Fill(file, chunk, count);
                int last = Array.LastIndexOf(chunk, LineFeed, count - 1, count);
                if (last >= 0)
                {
                    return end - count + last + 1;
                }

                end -= count;
            }

            return 0;
        }

        private static void Fill(FileStream file, byte[] chunk, int count)
        {
            int done = 0;
            while (done < count)
            {
                int read = file.Read(chunk, done, count - done);
                if (read <= 0)
                {
                    throw new EndOfStreamException();
                }

                done += read;
            }
        }
    }
}
