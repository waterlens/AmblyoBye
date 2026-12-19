using System;
using System.Globalization;
using Unity.Collections;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Takes frames out of movies and reads and writes JPEG files with the classes of Android. All members, the constructor
    /// and Dispose included, belong to one thread that is attached to the Java VM. Failures are exceptions, and whatever
    /// happens, no Java object stays behind.
    /// </summary>
    internal sealed class AndroidFrameGrabber : IDisposable
    {
        // android.media.MediaMetadataRetriever
        private const int DurationKey = 9;
        private const int HasVideoKey = 17;
        private const int VideoWidthKey = 18;
        private const int VideoHeightKey = 19;
        private const int ClosestSyncFrame = 2;

        // Any negative time: Android chooses the frame.
        private const long TypicalFrame = -1;

        // android.os.Process.THREAD_PRIORITY_LOWEST
        private const int LowestPriority = 19;

        // Android scales without averaging: it keeps 2 x 2 source pixels for each target pixel and skips the others. So it only
        // brings 4K down to a size that is cheap to copy, and the last step is ours.
        private const int SmallestSide = VideoThumbnailService.TextureWidth;
        private const int LargestSide = VideoThumbnailService.TextureWidth * 4;

        private const int JpegQuality = 85;

        private IntPtr _retriever;
        private IntPtr _bitmap;
        private IntPtr _bitmapFactory;
        private IntPtr _fileStream;
        private IntPtr _argb8888;
        private IntPtr _jpeg;

        private readonly IntPtr _newRetriever;
        private readonly IntPtr _setDataSource;
        private readonly IntPtr _extractMetadata;
        private readonly IntPtr _getScaledFrameAtTime;
        private readonly IntPtr _releaseRetriever;
        private readonly IntPtr _createBitmap;
        private readonly IntPtr _copyBitmap;
        private readonly IntPtr _copyPixelsToBuffer;
        private readonly IntPtr _copyPixelsFromBuffer;
        private readonly IntPtr _compress;
        private readonly IntPtr _recycle;
        private readonly IntPtr _getConfig;
        private readonly IntPtr _getWidth;
        private readonly IntPtr _getHeight;
        private readonly IntPtr _getRowBytes;
        private readonly IntPtr _getByteCount;
        private readonly IntPtr _decodeFile;
        private readonly IntPtr _newFileStream;
        private readonly IntPtr _closeFileStream;

        // Native memory, because Java can write into it directly.
        private NativeArray<byte> _frame;
        private NativeArray<byte> _candidate;
        private NativeArray<byte> _picture;

        public AndroidFrameGrabber()
        {
            CheckedJni.PushFrame();
            try
            {
                _retriever = CheckedJni.FindClass("android/media/MediaMetadataRetriever");
                _newRetriever = CheckedJni.FindMethod(_retriever, "<init>", "()V");
                _setDataSource = CheckedJni.FindMethod(_retriever, "setDataSource", "(Ljava/lang/String;)V");
                _extractMetadata = CheckedJni.FindMethod(_retriever, "extractMetadata", "(I)Ljava/lang/String;");
                _getScaledFrameAtTime = CheckedJni.FindMethod(_retriever, "getScaledFrameAtTime", "(JIII)Landroid/graphics/Bitmap;");
                _releaseRetriever = CheckedJni.FindMethod(_retriever, "release", "()V");

                _bitmap = CheckedJni.FindClass("android/graphics/Bitmap");
                _createBitmap = CheckedJni.FindStaticMethod(_bitmap, "createBitmap", "(IILandroid/graphics/Bitmap$Config;)Landroid/graphics/Bitmap;");
                _copyBitmap = CheckedJni.FindMethod(_bitmap, "copy", "(Landroid/graphics/Bitmap$Config;Z)Landroid/graphics/Bitmap;");
                _copyPixelsToBuffer = CheckedJni.FindMethod(_bitmap, "copyPixelsToBuffer", "(Ljava/nio/Buffer;)V");
                _copyPixelsFromBuffer = CheckedJni.FindMethod(_bitmap, "copyPixelsFromBuffer", "(Ljava/nio/Buffer;)V");
                _compress = CheckedJni.FindMethod(_bitmap, "compress", "(Landroid/graphics/Bitmap$CompressFormat;ILjava/io/OutputStream;)Z");
                _recycle = CheckedJni.FindMethod(_bitmap, "recycle", "()V");
                _getConfig = CheckedJni.FindMethod(_bitmap, "getConfig", "()Landroid/graphics/Bitmap$Config;");
                _getWidth = CheckedJni.FindMethod(_bitmap, "getWidth", "()I");
                _getHeight = CheckedJni.FindMethod(_bitmap, "getHeight", "()I");
                _getRowBytes = CheckedJni.FindMethod(_bitmap, "getRowBytes", "()I");
                _getByteCount = CheckedJni.FindMethod(_bitmap, "getByteCount", "()I");
                _argb8888 = CheckedJni.ReadConstant("android/graphics/Bitmap$Config", "ARGB_8888");
                _jpeg = CheckedJni.ReadConstant("android/graphics/Bitmap$CompressFormat", "JPEG");

                _bitmapFactory = CheckedJni.FindClass("android/graphics/BitmapFactory");
                _decodeFile = CheckedJni.FindStaticMethod(_bitmapFactory, "decodeFile", "(Ljava/lang/String;)Landroid/graphics/Bitmap;");

                _fileStream = CheckedJni.FindClass("java/io/FileOutputStream");
                _newFileStream = CheckedJni.FindMethod(_fileStream, "<init>", "(Ljava/lang/String;)V");
                _closeFileStream = CheckedJni.FindMethod(_fileStream, "close", "()V");

                _candidate = new NativeArray<byte>(CoverImage.PictureBytes, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                _picture = new NativeArray<byte>(CoverImage.PictureBytes, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                CheckedJni.PopFrame();
            }
        }

        /// <summary>320 x 180 pixels, rows from the top down. Result of the last successful call.</summary>
        public ReadOnlySpan<byte> Picture => _picture.AsReadOnlySpan();

        /// <summary>Moves the calling thread to the end of the queue for processor time.</summary>
        public static void LowerThreadPriority()
        {
            CheckedJni.PushFrame();
            IntPtr process = IntPtr.Zero;
            try
            {
                process = CheckedJni.FindClass("android/os/Process");
                IntPtr setThreadPriority = CheckedJni.FindStaticMethod(process, "setThreadPriority", "(I)V");
                CheckedJni.CallStaticVoid(process, setThreadPriority, CheckedJni.Int(LowestPriority));
            }
            catch (InvalidOperationException)
            {
                // Covers at a normal priority are better than none.
            }
            finally
            {
                CheckedJni.DeleteGlobal(ref process);
                CheckedJni.PopFrame();
            }
        }

        /// <summary>
        /// Takes a frame that shows something. False when <paramref name="shouldStop"/> interrupted the search; it is asked
        /// between two frames.
        /// </summary>
        public bool TryGrab(string moviePath, Func<bool> shouldStop)
        {
            CheckedJni.PushFrame();
            IntPtr retriever = IntPtr.Zero;
            try
            {
                retriever = CheckedJni.New(_retriever, _newRetriever);
                CheckedJni.CallVoid(retriever, _setDataSource, CheckedJni.Object(CheckedJni.NewText(ToDataSource(moviePath))));
                if (ReadMetadata(retriever, HasVideoKey) == null)
                {
                    throw new InvalidOperationException("the file has no pictures");
                }

                // A square box: the frame keeps its shape and fits inside, also when the movie is rotated.
                long longerSide = Math.Max(ReadNumber(retriever, VideoWidthKey), ReadNumber(retriever, VideoHeightKey));
                int side = longerSide > 0 ? (int)Math.Min(Math.Max(longerSide, SmallestSide), LargestSide) : LargestSide;

                Span<long> positions = stackalloc long[CoverImage.MaxPositions];
                positions = positions.Slice(0, CoverImage.GetPositions(ReadNumber(retriever, DurationKey), positions));
                int bestContrast = -1;
                foreach (long milliseconds in positions)
                {
                    if (shouldStop())
                    {
                        return false;
                    }

                    if (!TryReadFrame(retriever, milliseconds * 1000, side))
                    {
                        continue;
                    }

                    int contrast = CoverImage.MeasureContrast(_candidate.AsReadOnlySpan(), out bool isBlank);
                    if (contrast > bestContrast)
                    {
                        bestContrast = contrast;
                        (_picture, _candidate) = (_candidate, _picture);
                    }

                    if (!isBlank)
                    {
                        break;
                    }
                }

                if (bestContrast < 0)
                {
                    if (!TryReadFrame(retriever, TypicalFrame, side))
                    {
                        throw new InvalidOperationException("no frame could be decoded");
                    }

                    (_picture, _candidate) = (_candidate, _picture);
                }

                return true;
            }
            finally
            {
                CheckedJni.CallQuietly(retriever, _releaseRetriever);
                CheckedJni.PopFrame();
            }
        }

        public void ReadJpeg(string path)
        {
            CheckedJni.PushFrame();
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                bitmap = CheckedJni.CallStaticObject(_bitmapFactory, _decodeFile, CheckedJni.Object(CheckedJni.NewText(path)));
                if (bitmap == IntPtr.Zero)
                {
                    throw new InvalidOperationException("the file is not a picture");
                }

                ReadPixels(bitmap, _picture);
            }
            finally
            {
                CheckedJni.CallQuietly(bitmap, _recycle);
                CheckedJni.PopFrame();
            }
        }

        /// <summary>Writes <see cref="Picture"/>.</summary>
        public void WriteJpeg(string path)
        {
            CheckedJni.PushFrame();
            IntPtr bitmap = IntPtr.Zero;
            IntPtr stream = IntPtr.Zero;
            try
            {
                bitmap = CheckedJni.CallStaticObject(_bitmap, _createBitmap, CheckedJni.Int(CoverImage.Width), CheckedJni.Int(CoverImage.Height), CheckedJni.Object(_argb8888));
                if (bitmap == IntPtr.Zero)
                {
                    throw new InvalidOperationException("no memory for the picture");
                }

                CheckedJni.CallVoid(bitmap, _copyPixelsFromBuffer, CheckedJni.Object(CheckedJni.NewBuffer(_picture)));
                stream = CheckedJni.New(_fileStream, _newFileStream, CheckedJni.Object(CheckedJni.NewText(path)));
                bool isComplete = CheckedJni.CallBoolean(bitmap, _compress, CheckedJni.Object(_jpeg), CheckedJni.Int(JpegQuality), CheckedJni.Object(stream));

                // Not left to the clean-up, because a full disk may show only now.
                IntPtr written = stream;
                stream = IntPtr.Zero;
                CheckedJni.CallVoid(written, _closeFileStream);
                if (!isComplete)
                {
                    throw new InvalidOperationException("the picture could not be written");
                }
            }
            finally
            {
                CheckedJni.CallQuietly(stream, _closeFileStream);
                CheckedJni.CallQuietly(bitmap, _recycle);
                CheckedJni.PopFrame();
            }
        }

        public void Dispose()
        {
            CheckedJni.DeleteGlobal(ref _retriever);
            CheckedJni.DeleteGlobal(ref _bitmap);
            CheckedJni.DeleteGlobal(ref _bitmapFactory);
            CheckedJni.DeleteGlobal(ref _fileStream);
            CheckedJni.DeleteGlobal(ref _argb8888);
            CheckedJni.DeleteGlobal(ref _jpeg);
            Free(ref _frame);
            Free(ref _candidate);
            Free(ref _picture);
        }

        /// <summary>Android takes everything before a colon for the scheme of an address; an escaped file address has no other colon.</summary>
        private static string ToDataSource(string path)
        {
            return path.IndexOf(':') < 0 ? path : "file://" + Uri.EscapeDataString(path).Replace("%2F", "/");
        }

        // False when there is no frame at this position. Otherwise the frame is in _candidate.
        private bool TryReadFrame(IntPtr retriever, long microseconds, int side)
        {
            IntPtr bitmap = CheckedJni.CallObject(retriever, _getScaledFrameAtTime,
                CheckedJni.Long(microseconds), CheckedJni.Int(ClosestSyncFrame), CheckedJni.Int(side), CheckedJni.Int(side));
            if (bitmap == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                ReadPixels(bitmap, _candidate);
                return true;
            }
            finally
            {
                // Without this, megabytes of pixels wait for the garbage collector of Java.
                CheckedJni.CallQuietly(bitmap, _recycle);
            }
        }

        private void ReadPixels(IntPtr bitmap, NativeArray<byte> picture)
        {
            IntPtr converted = IntPtr.Zero;
            try
            {
                // HDR frames can have ten bits per channel.
                if (!UnityEngine.AndroidJNI.IsSameObject(CheckedJni.CallObject(bitmap, _getConfig), _argb8888))
                {
                    converted = CheckedJni.CallObject(bitmap, _copyBitmap, CheckedJni.Object(_argb8888), CheckedJni.Bool(false));
                    if (converted == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("the frame has an unknown format");
                    }

                    bitmap = converted;
                }

                int width = CheckedJni.CallInt(bitmap, _getWidth);
                int height = CheckedJni.CallInt(bitmap, _getHeight);
                int stride = CheckedJni.CallInt(bitmap, _getRowBytes);
                int byteCount = CheckedJni.CallInt(bitmap, _getByteCount);
                if (width <= 0 || height <= 0 || stride < width * 4 || byteCount < stride * height)
                {
                    throw new InvalidOperationException("the frame has an unknown layout");
                }

                if (_frame.Length < byteCount)
                {
                    Free(ref _frame);
                    _frame = new NativeArray<byte>(byteCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                }

                CheckedJni.CallVoid(bitmap, _copyPixelsToBuffer, CheckedJni.Object(CheckedJni.NewBuffer(_frame)));
                CoverImage.CropAndScale(_frame.AsReadOnlySpan(), width, height, stride, picture.AsSpan());
            }
            finally
            {
                CheckedJni.CallQuietly(converted, _recycle);
            }
        }

        private string ReadMetadata(IntPtr retriever, int key)
        {
            return CheckedJni.CallText(retriever, _extractMetadata, CheckedJni.Int(key));
        }

        // Zero when the value is unknown.
        private long ReadNumber(IntPtr retriever, int key)
        {
            return long.TryParse(ReadMetadata(retriever, key), NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number : 0;
        }

        private static void Free(ref NativeArray<byte> memory)
        {
            if (memory.IsCreated)
            {
                memory.Dispose();
                memory = default;
            }
        }
    }
}
