using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEngine;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Does one job at a time on a thread of the lowest priority, which sleeps in between. Nothing is queued here, so there is
    /// nothing to take back when requests are cleared, the app is paused or the service is disposed: only the running job has
    /// to stop. All members are called on the main thread and none of them waits.
    /// </summary>
    internal sealed class CoverWorker : IDisposable
    {
        // The service calls IsFinished in every frame. Silence means that the app is paused: the headset was taken off.
        private const double PausedAfterSeconds = 1.0;

        private readonly CoverFolder _folder;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly byte[] _pixels = new byte[CoverImage.MipChainBytes];

        private CoverJob _waiting;
        private CoverJob _finished;
        private long _lastSign;
        private volatile bool _isStopping;

        public CoverWorker(CoverFolder folder)
        {
            _folder = folder;
            new Thread(Run) { Name = "Covers", IsBackground = true, Priority = System.Threading.ThreadPriority.Lowest }.Start();
        }

        /// <summary>
        /// The picture of the last finished job, laid out for a texture: all mip levels, rows from the bottom up. Valid until
        /// the next job starts.
        /// </summary>
        public byte[] Pixels => _pixels;

        public void Start(CoverJob job)
        {
            Volatile.Write(ref _lastSign, Stopwatch.GetTimestamp());
            Volatile.Write(ref _waiting, job);
            _wake.Set();
        }

        /// <summary>Called in every frame while the job runs.</summary>
        public bool IsFinished(CoverJob job)
        {
            Volatile.Write(ref _lastSign, Stopwatch.GetTimestamp());
            return Volatile.Read(ref _finished) == job;
        }

        /// <summary>The thread cleans up and ends by itself, at the latest when the frame it is working on is decoded.</summary>
        public void Dispose()
        {
            _isStopping = true;
            _wake.Set();
        }

        private void Run()
        {
            bool isAttached = false;
            AndroidFrameGrabber grabber = null;
            try
            {
                string problem = null;
                try
                {
                    isAttached = AndroidJNI.AttachCurrentThread() == 0;
                    if (!isAttached)
                    {
                        throw new InvalidOperationException("the thread cannot use Java");
                    }

                    AndroidFrameGrabber.LowerThreadPriority();
                    grabber = new AndroidFrameGrabber();
                }
                catch (Exception exception)
                {
                    problem = exception.Message;
                }

                while (true)
                {
                    _wake.WaitOne();
                    if (_isStopping)
                    {
                        return;
                    }

                    CoverJob job = Interlocked.Exchange(ref _waiting, null);
                    if (job != null)
                    {
                        Execute(job, grabber, problem);
                        Volatile.Write(ref _finished, job);
                    }
                }
            }
            catch (Exception exception)
            {
                // An exception that leaves a thread can end the app.
                UnityEngine.Debug.LogException(exception);
            }
            finally
            {
                grabber?.Dispose();
                if (isAttached)
                {
                    // Java ends the app when a thread ends without this.
                    AndroidJNI.DetachCurrentThread();
                }
            }
        }

        private void Execute(CoverJob job, AndroidFrameGrabber grabber, string problem)
        {
            long start = Stopwatch.GetTimestamp();
            try
            {
                if (job.Task == CoverTask.OpenFolder)
                {
                    job.Content = _folder.Open();
                }
                else if (job.Task == CoverTask.Delete)
                {
                    job.Files.ForEach(_folder.Delete);
                }
                else if (grabber == null)
                {
                    job.Outcome = CoverOutcome.Unavailable;
                    job.Error = problem;
                }
                else if (job.Task == CoverTask.Load)
                {
                    Load(job, grabber);
                }
                else
                {
                    Create(job, grabber);
                }
            }
            catch (Exception exception)
            {
                job.Outcome = CoverOutcome.Failed;
                job.Error = exception.Message;
            }

            job.Seconds = GetSecondsSince(start);
        }

        private void Load(CoverJob job, AndroidFrameGrabber grabber)
        {
            string path = _folder.GetPicturePath(job.Key);
            try
            {
                if (!CoverFolder.IsCompletePicture(path))
                {
                    throw new InvalidDataException("the file is incomplete");
                }

                grabber.ReadJpeg(path);
                CoverImage.BuildMipChain(grabber.Picture, _pixels);
            }
            catch (Exception)
            {
                // The service orders a new one.
                _folder.Delete(job.Key);
                throw;
            }
        }

        private void Create(CoverJob job, AndroidFrameGrabber grabber)
        {
            if (!File.Exists(job.Movie.FullPath))
            {
                job.Outcome = CoverOutcome.Missing;
                job.Error = "the file is gone";
                return;
            }

            _folder.SetFailedSessions(job.Key, job.FailedSessions + 1);
            bool isFound;
            try
            {
                isFound = grabber.TryGrab(job.Movie.FullPath, () => ShouldStop(job)) && !job.IsRemoved;
            }
            catch (Exception)
            {
                if (job.IsMoviePlaying)
                {
                    _folder.SetFailedSessions(job.Key, job.FailedSessions);
                }

                throw;
            }

            if (!isFound)
            {
                _folder.SetFailedSessions(job.Key, job.FailedSessions);
                job.Outcome = CoverOutcome.Stopped;
                return;
            }

            CoverImage.BuildMipChain(grabber.Picture, _pixels);
            Store(job, grabber);
        }

        // Without a file the cover is shown all the same, it only has to be made again in the next session.
        private void Store(CoverJob job, AndroidFrameGrabber grabber)
        {
            try
            {
                grabber.WriteJpeg(_folder.GetTempPath(job.Key));
                _folder.Commit(job.Key);
                job.IsStored = true;
            }
            catch (Exception exception)
            {
                _folder.DeleteTemp(job.Key);
                _folder.SetFailedSessions(job.Key, job.FailedSessions);
                job.StoreError = exception.Message;
            }
        }

        private bool ShouldStop(CoverJob job)
        {
            return _isStopping || job.IsCancelled || GetSecondsSince(Volatile.Read(ref _lastSign)) > PausedAfterSeconds;
        }

        private static double GetSecondsSince(long timestamp)
        {
            return (Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
        }
    }
}
