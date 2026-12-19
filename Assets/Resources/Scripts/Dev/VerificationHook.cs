#if AMBLYOBYE_VERIFY
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AmblyoBye.Cinema;
using AmblyoBye.Core;
using AmblyoBye.Gabor;
using AmblyoBye.Media;
using AmblyoBye.Therapy;
using AmblyoBye.UI;
using TMPro;
using Unity.Profiling;
using Unity.VRTemplate;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.LowLevel;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.Video;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.UI;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace AmblyoBye.Dev
{
    /// <summary>
    /// Lets a computer operate the app through adb and photograph it, so that a build can be checked while nobody wears the
    /// headset. Exists only in builds with AMBLYOBYE_VERIFY.
    /// </summary>
    /// <remarks>
    /// Commands are the lines of files/Verify/command.txt. Each answers with one line "[VERIFY] n ok|FAIL command | detail" in
    /// logcat and in files/Verify/log.txt, and the last line is "[VERIFY] done". If the app cannot read the file, the same text
    /// can come in the intent extra "verify".
    /// </remarks>
    internal sealed class VerificationHook : MonoBehaviour
    {
        private const int HookVersion = 10;
        private const string IntentExtra = "verify";
        private const string CommandFile = "command.txt";
        private const string FinishedFile = "command.done";
        private const float PollSeconds = 1f;
        private const float ConnectSeconds = 0.1f;

        private readonly VerificationApp _app = new VerificationApp();
        private VerificationCommands _commands;
        private string _halfRead;
        private string _finished;
        private bool _isFileBroken;
        private bool _isIntentBroken;
        private bool _isBusy;
        private float _nextPoll;
        private int _number;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            VerificationLog.Open();
            var host = new GameObject(nameof(VerificationHook));
            DontDestroyOnLoad(host);
            host.AddComponent<VerificationHook>();
            VerificationPerf.MarkStartOfUpdate();
        }

        private void Awake()
        {
            _commands = new VerificationCommands(_app);
            _finished = VerificationLog.Read(FinishedFile);
            VerificationLog.Write($"hook {HookVersion} started in version {Application.version}, the app is silent until \"sound on\"");
        }

        private void Update()
        {
            _app.KeepSilent();
            _commands.HoldRay();
            _commands.Gabor.Step(Time.unscaledDeltaTime);
            if (_isBusy || Time.realtimeSinceStartup < _nextPoll)
            {
                return;
            }

            bool isConnected = _app.TryConnect();
            _nextPoll = Time.realtimeSinceStartup + (isConnected ? PollSeconds : ConnectSeconds);
            string text = isConnected ? ReadCommandFile() ?? ReadIntent() : null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                _isBusy = true;
                StartCoroutine(RunBatch(VerifyText.SplitBatch(text)));
            }
        }

        private IEnumerator RunBatch(List<string> lines)
        {
            string label = string.Empty;
            int count = 0;
            int failed = 0;
            int errors = VerificationLog.ErrorCount;
            foreach (string line in lines)
            {
                if (line.StartsWith("batch ", StringComparison.Ordinal))
                {
                    label = line.Substring(6).Trim() + " ";
                    continue;
                }

                var answer = new VerifyAnswer();
                yield return Run(line, answer);
                count++;
                failed += answer.IsFailed ? 1 : 0;
                VerificationLog.Write($"{++_number} {(answer.IsFailed ? "FAIL" : "ok")} {line} | {answer.Detail}");
            }

            _commands.EndBatch();
            VerificationLog.Write($"done {label}commands={count} failed={failed} appErrors={VerificationLog.ErrorCount - errors}");
            _isBusy = false;
        }

        // The enumerators are run here instead of by Unity: an exception in a nested coroutine would end the batch silently.
        private IEnumerator Run(string line, VerifyAnswer answer)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(Begin(line, answer));
            while (stack.Count > 0)
            {
                object current = null;
                try
                {
                    if (!stack.Peek().MoveNext())
                    {
                        stack.Pop();
                        continue;
                    }

                    current = stack.Peek().Current;
                }
                catch (Exception exception)
                {
                    answer.Fail(exception is VerifyException ? exception.Message : exception.ToString());
                    while (stack.Count > 0)
                    {
                        (stack.Pop() as IDisposable)?.Dispose();
                    }
                }

                if (current is IEnumerator nested)
                {
                    stack.Push(nested);
                }
                else
                {
                    yield return current;
                }
            }
        }

        private IEnumerator Begin(string line, VerifyAnswer answer)
        {
            yield return _commands.Execute(new VerifyArgs(line), answer);
        }

        // A file that is still being written must not run half: it counts when it ends with a line break, or when it has not
        // changed since the last look.
        private string ReadCommandFile()
        {
            try
            {
                var file = new FileInfo(VerificationLog.GetPath(CommandFile));
                string signature = file.Exists ? file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + ":" + file.Length : _finished;
                if (signature == _finished)
                {
                    return null;
                }

                string text = File.ReadAllText(file.FullName);
                if (!text.EndsWith("\n", StringComparison.Ordinal) && text != _halfRead)
                {
                    _halfRead = text;
                    return null;
                }

                _halfRead = null;
                Remove(file, signature);
                return text;
            }
            catch (Exception exception)
            {
                ReportOnce(ref _isFileBroken, "cannot read " + CommandFile + ", use the intent extra: " + exception.Message);
                return null;
            }
        }

        // A file that belongs to the adb shell may be readable but not removable. It must not run again, not even after a restart.
        private void Remove(FileInfo file, string signature)
        {
            try
            {
                file.Delete();
            }
            catch (Exception)
            {
                _finished = signature;
                VerificationLog.Save(FinishedFile, signature);
            }
        }

        private string ReadIntent()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
                {
                    string text = intent?.Call<string>("getStringExtra", IntentExtra);
                    if (!string.IsNullOrEmpty(text))
                    {
                        intent.Call("removeExtra", IntentExtra);
                    }

                    return text;
                }
            }
            catch (Exception exception)
            {
                ReportOnce(ref _isIntentBroken, "cannot read the intent: " + exception.Message);
            }
#endif
            return null;
        }

        private static void ReportOnce(ref bool isReported, string problem)
        {
            if (!isReported)
            {
                isReported = true;
                VerificationLog.Write("FAIL " + problem);
            }
        }
    }

    /// <summary>An expected failure whose message says everything.</summary>
    internal sealed class VerifyException : Exception
    {
        internal VerifyException(string message)
            : base(message)
        {
        }
    }

    internal sealed class VerifyAnswer
    {
        private readonly List<string> _parts = new List<string>();

        internal bool IsFailed { get; private set; }

        internal string Detail => string.Join("; ", _parts);

        internal void Add(string part)
        {
            _parts.Add(part);
        }

        internal void Fail(string reason)
        {
            IsFailed = true;
            _parts.Add(reason);
        }
    }

    /// <summary>The folder files/Verify with everything the hook writes, and the count of errors in the app.</summary>
    internal static class VerificationLog
    {
        private const string LogFile = "log.txt";
        private const int LongestLine = 900;

        private static string _folder;
        private static int _errorCount;

        internal static int ErrorCount => Volatile.Read(ref _errorCount);

        internal static void Open()
        {
            _folder = Path.Combine(Application.persistentDataPath, "Verify");
            try
            {
                Directory.CreateDirectory(_folder);

                // The pictures show the user's movies, so no gallery may pick them up.
                File.WriteAllText(GetPath(".nomedia"), string.Empty);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }

            Application.logMessageReceivedThreaded += (message, stackTrace, type) =>
            {
                if (type != LogType.Log && type != LogType.Warning)
                {
                    Interlocked.Increment(ref _errorCount);
                }
            };
        }

        internal static string GetPath(string fileName)
        {
            return Path.Combine(_folder, fileName);
        }

        /// <summary>Titles of movies do not belong here: these lines are quoted in reports.</summary>
        internal static void Write(string text)
        {
            // Passed as an argument, because messages may contain braces.
            Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", "[VERIFY] " + VerifyText.OneLine(text, LongestLine));
            try
            {
                // Logcat on the headset forgets within a minute or two, and cuts long lines.
                string time = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
                File.AppendAllText(GetPath(LogFile), $"{time} [VERIFY] {VerifyText.OneLine(text, int.MaxValue)}\n");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[VERIFY] cannot write " + LogFile + ": " + exception.Message);
            }
        }

        internal static void Save(string fileName, string text)
        {
            File.WriteAllText(GetPath(fileName), text);
        }

        internal static string Read(string fileName)
        {
            try
            {
                return File.Exists(GetPath(fileName)) ? File.ReadAllText(GetPath(fileName)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>Text handling without any engine call, so that it can be tested on a computer.</summary>
    internal static class VerifyText
    {
        private static readonly Regex DeletionWords = new Regex("删除|永久|delete|permanent", RegexOptions.IgnoreCase);
        private static readonly Regex CancelWords = new Regex("取消|返回|保留|cancel|back|keep", RegexOptions.IgnoreCase);

        internal static List<string> SplitBatch(string text)
        {
            var lines = new List<string>();
            foreach (string part in text.TrimStart('\uFEFF').Split('\n', '\r', ';'))
            {
                string line = part.Trim();
                if (line.Length > 0 && line[0] != '#')
                {
                    lines.Add(line);
                }
            }

            return lines;
        }

        internal static string OneLine(string text, int longest)
        {
            string line = (text ?? string.Empty).Replace("\r", string.Empty).Replace('\n', ' ');
            return line.Length > longest ? line.Substring(0, longest) + "..." : line;
        }

        internal static string Number(double value, string format = "0.##")
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        internal static float ToNumber(string text)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && !float.IsNaN(number) &&
                   !float.IsInfinity(number)
                ? number
                : throw new VerifyException("'" + text + "' is not a number");
        }

        /// <summary>"pictures of today" becomes a name that every file system and every shell accepts.</summary>
        internal static string ToFileName(string text)
        {
            string name = Regex.Replace(text, "[^A-Za-z0-9_-]+", "_");
            return name.Length > 0 ? name : "picture";
        }

        /// <summary>
        /// "Rail/TabTherapy" matches every path that ends with TabTherapy and has Rail somewhere above it. "*" stands for any
        /// characters of one name.
        /// </summary>
        internal static Regex GetPathPattern(string query)
        {
            string[] names = query.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            return new Regex("^(?:.*/)?" + string.Join("/(?:.*/)?", Array.ConvertAll(names, name => Escape(name, "[^/]*"))) + "$");
        }

        /// <summary>The whole text, with "*" for any characters.</summary>
        internal static Regex GetTextPattern(string text)
        {
            return new Regex("^" + Escape(text, ".*") + "$", RegexOptions.Singleline);
        }

        /// <summary>Separates the "[2]" at the end, which picks one of several hits. -1 when there is none.</summary>
        internal static string SplitIndex(string query, out int index)
        {
            Match match = Regex.Match(query, @"^(.+?)\s*\[(\d{1,6})\]$");
            index = match.Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : -1;
            return match.Success ? match.Groups[1].Value : query;
        }

        /// <summary>
        /// Separates the two numbers at the end of "HudScrubBar 0.7 0.5": a place as shares of width and height from the top left
        /// corner. Without them it is the middle.
        /// </summary>
        internal static string SplitPlace(string query, out float x, out float y)
        {
            Match match = Regex.Match(query, @"^(.+?)\s+(\d*\.?\d+)\s+(\d*\.?\d+)$");
            x = match.Success ? ToNumber(match.Groups[2].Value) : 0.5f;
            y = match.Success ? ToNumber(match.Groups[3].Value) : 0.5f;
            return match.Success ? match.Groups[1].Value : query;
        }

        /// <summary>
        /// True when a click on this button of a dialog could delete something else than our own test files, whose names the dialog
        /// may show without underscores.
        /// </summary>
        internal static bool IsForbidden(string dialog, string button, string testFilePrefix)
        {
            string plain = Regex.Replace(dialog, @"[^\w]|_", string.Empty);
            return DeletionWords.IsMatch(dialog) && !CancelWords.IsMatch(button) &&
                   plain.IndexOf(testFilePrefix.Replace("_", string.Empty), StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>Linear interpolation between the neighbours. The values must be sorted.</summary>
        internal static float Percentile(float[] sorted, int count, float percent)
        {
            float position = percent / 100f * (count - 1);
            int below = (int)position;
            int above = Math.Min(count - 1, below + 1);
            return sorted[below] + (sorted[above] - sorted[below]) * (position - below);
        }

        private static string Escape(string text, string anything)
        {
            return Regex.Escape(text).Replace("\\*", anything);
        }
    }

    /// <summary>The blob pattern of DichopticCore.hlsl calculated by the processor, to tell how much of the movie an eye gets to see.</summary>
    internal static class VerifyPattern
    {
        private const int Columns = 64;
        private const int Rows = 36;
        private const float FeatherHalfWidth = 0.05f;

        /// <summary>The share of the picture that is open for the left eye, 0 to 1. The right eye has the rest.</summary>
        internal static float GetLeftShare(Vector2 offset, Vector2 previousOffset, float morph, Vector2 stretch, float scale, float clipping)
        {
            float weight = SmoothStep(0f, 1f, morph);
            var contrast = (float)Math.Sqrt(weight * weight + (1f - weight) * (1f - weight));
            float sum = 0f;
            for (int i = 0; i < Columns * Rows; i++)
            {
                float x = (i % Columns + 0.5f) / Columns * stretch.x;
                float y = (i / Columns + 0.5f) / Rows * stretch.y;
                float noise = GetNoise((x + offset.x) * scale, (y + offset.y) * scale);
                if (morph < 1f)
                {
                    float previous = GetNoise((x + previousOffset.x) * scale, (y + previousOffset.y) * scale);
                    noise = 0.5f + (previous + (noise - previous) * weight - 0.5f) / contrast;
                }

                sum += SmoothStep(1f - clipping - FeatherHalfWidth, 1f - clipping + FeatherHalfWidth, noise);
            }

            return sum / (Columns * Rows);
        }

        private static float GetNoise(float x, float y)
        {
            var left = (float)Math.Floor(x);
            var bottom = (float)Math.Floor(y);
            x -= left;
            y -= bottom;
            float a = GetSlope(left, bottom, x, y);
            float b = GetSlope(left, bottom + 1f, x, y - 1f);
            float c = GetSlope(left + 1f, bottom, x - 1f, y);
            float d = GetSlope(left + 1f, bottom + 1f, x - 1f, y - 1f);
            x = x * x * x * (x * (x * 6f - 15f) + 10f);
            y = y * y * y * (y * (y * 6f - 15f) + 10f);
            a += (b - a) * y;
            c += (d - c) * y;
            return a + (c - a) * x + 0.5f;
        }

        // Every corner of the grid has a direction of its own, which comes from a hash of its position.
        private static float GetSlope(float column, float row, float x, float y)
        {
            float hash = GetRemainder(column);
            hash = GetRemainder((float)((float)((float)(34f * hash) + 1f) * hash)) + GetRemainder(row);
            hash = GetRemainder((float)((float)((float)(34f * hash) + 1f) * hash));
            hash = (float)(hash * (1f / 41f));
            hash = (float)((float)(hash - (float)Math.Floor(hash)) * 2f) - 1f;
            float directionX = hash - (float)Math.Floor(hash + 0.5f);
            float directionY = Math.Abs(hash) - 0.5f;
            return (directionX * x + directionY * y) / (float)Math.Sqrt(directionX * directionX + directionY * directionY);
        }

        // This is what the shader compiler makes of "value % 289". Its rounding is part of the pattern: an exact remainder gives
        // every corner another direction. Hence the casts, which forbid a higher precision in between.
        private static float GetRemainder(float value)
        {
            float quotient = Math.Abs((float)(value * (1f / 289f)));
            var remainder = (float)((float)(quotient - (float)Math.Floor(quotient)) * 289f);
            return value < 0f ? -remainder : remainder;
        }

        private static float SmoothStep(float from, float to, float value)
        {
            float t = Math.Min(1f, Math.Max(0f, (value - from) / (to - from)));
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>One command line: the command, its values, and options such as "stick=0,-1". Double quotes keep spaces.</summary>
    internal sealed class VerifyArgs
    {
        private static readonly string[] OptionNames = { "force", "stick" };

        private readonly List<string> _values = new List<string>();
        private readonly Dictionary<string, string> _options = new Dictionary<string, string>(StringComparer.Ordinal);

        internal VerifyArgs(string line)
        {
            foreach (Match match in Regex.Matches(line, "(?:\"[^\"]*\"|\\S)+"))
            {
                string token = match.Value.Replace("\"", string.Empty);
                int equals = token.IndexOf('=');
                if (Command == null)
                {
                    Command = token.ToLowerInvariant();
                }
                else if (equals > 0 && Array.IndexOf(OptionNames, token.Substring(0, equals)) >= 0)
                {
                    _options[token.Substring(0, equals)] = token.Substring(equals + 1);
                }
                else
                {
                    _values.Add(token);
                }
            }
        }

        internal string Command { get; }

        /// <summary>All values, for names that contain spaces.</summary>
        internal string Text => string.Join(" ", _values);

        internal bool Has(string option)
        {
            return _options.ContainsKey(option);
        }

        internal string Value(int index, string fallback)
        {
            return index < _values.Count ? _values[index] : fallback;
        }

        internal string TextFrom(int index)
        {
            return index < _values.Count ? string.Join(" ", _values.GetRange(index, _values.Count - index)) : string.Empty;
        }

        internal float Number(int index, float fallback)
        {
            return index < _values.Count ? VerifyText.ToNumber(_values[index]) : fallback;
        }

        internal Vector2 Pair(string option)
        {
            string[] parts = _options[option].Split(',');
            return parts.Length == 2
                ? new Vector2(VerifyText.ToNumber(parts[0]), VerifyText.ToNumber(parts[1]))
                : throw new VerifyException(option + " needs two numbers, like " + option + "=0,-1");
        }
    }

    /// <summary>The filter at one moment: exactly what is on the material that draws it, and what it leaves to each eye.</summary>
    internal sealed class FilterValues
    {
        private readonly StringBuilder _text = new StringBuilder();
        private readonly StringBuilder _json = new StringBuilder();
        private readonly float _fade;
        private readonly float _openOnWhite;
        private readonly float _closedOnWhite;

        internal FilterValues(Material material)
        {
            Vector2 offset = AddPair("_BlobOffset");
            Vector2 previousOffset = AddPair("_PrevBlobOffset");
            float morph = AddNumber("_BlobMorph");
            Vector2 stretch = AddPair("_BlobStretch");
            float scale = AddNumber("_BlobScale");
            float clipping = AddNumber("_BlobClipping");
            float luminance = AddNumber("_Luminance");
            Color color = material.GetColor("_BlobColor");
            Add("_BlobColor", color.r, color.g, color.b, color.a);
            float fade = AddNumber("_MasterFade");

            float leftShare = VerifyPattern.GetLeftShare(offset, previousOffset, morph, stretch, scale, clipping);
            LeftPercent = 100f * (1f - fade * (1f - leftShare));
            RightPercent = 100f * (1f - fade * leftShare);
            _fade = fade;
            _openOnWhite = 1f - fade * (clipping < 0.5f ? 1f - luminance : 0f);
            _closedOnWhite = 1f - fade * (1f - Mathf.GammaToLinearSpace(color.g));

            Vector2 AddPair(string name)
            {
                Vector4 value = material.GetVector(name);
                Add(name, value.x, value.y);
                return value;
            }

            float AddNumber(string name)
            {
                float value = material.GetFloat(name);
                Add(name, value);
                return value;
            }

            // Nine digits give back the same float.
            void Add(string name, params float[] values)
            {
                string[] digits = Array.ConvertAll(values, value => VerifyText.Number(value, "G9"));
                _text.Append(' ').Append(name).Append('=').Append(string.Join(",", digits));
                _json.Append(_json.Length > 0 ? ", " : string.Empty).Append('"').Append(name).Append("\": ")
                    .Append(digits.Length == 1 ? digits[0] : "[" + string.Join(", ", digits) + "]");
            }
        }

        /// <summary>How much of the movie the left eye sees. Calculated from the values, not measured.</summary>
        internal float LeftPercent { get; }

        internal float RightPercent { get; }

        /// <summary>The same for the left eye, but from a picture of nothing than the filter in front of white. NaN when it has no contrast.</summary>
        internal float MeasureLeftPercent(Color32[] pixels)
        {
            float contrast = _openOnWhite - _closedOnWhite;
            float covered = 0f;
            foreach (Color32 pixel in pixels)
            {
                covered += Mathf.Clamp01((_openOnWhite - Mathf.GammaToLinearSpace(pixel.g / 255f)) / contrast);
            }

            return Mathf.Abs(contrast) < 0.02f ? float.NaN : 100f * (1f - _fade * covered / pixels.Length);
        }

        internal string Json => $"\"leftSeesPercent\": {VerifyText.Number(LeftPercent)}, \"rightSeesPercent\": {VerifyText.Number(RightPercent)}, " +
                                $"\"filter\": {{{_json}}}";

        public override string ToString()
        {
            return $"of the movie the left eye sees {VerifyText.Number(LeftPercent, "0.0")}%, the right eye {VerifyText.Number(RightPercent, "0.0")}%; filter{_text}";
        }
    }

    /// <summary>The way into the running app.</summary>
    internal sealed class VerificationApp
    {
        /// <summary>Only files whose name starts like this may be deleted.</summary>
        internal const string TestFilePrefix = "amblyobye_test_";

        private const string FilterShaderName = "AmblyoBye/Dichoptic Movie Unlit";
        private const float ConnectSeconds = 20f;

        private VideoPlayerRenderTexture _picture;
        private Renderer _filter;
        private VideoPlayer _player;
        private VideoThumbnailService _covers;
        private bool _isSilent = true;
        private bool _isFailureReported;
        private bool _hasList;
        private bool _hasScan;

        /// <summary>Null until the scene has built them.</summary>
        internal AppServices Services { get; private set; }

        internal MediaLibraryService Library => Require(Services?.Library, "the media library");

        internal MoviePlaybackController Playback => Require(Services?.Playback, "the playback controller");

        internal DichopticController Therapy => Require(Services?.Therapy, "the dichoptic controller");

        internal CinemaScreenController Cinema => Require(Services?.Cinema, "the cinema controller");

        /// <summary>The object that always covers exactly the movie picture.</summary>
        internal VideoPlayerRenderTexture Picture => Require(_picture, "the movie picture");

        /// <summary>Lies in front of the movie. Clear View switches it off, but the values stay on its material.</summary>
        internal Renderer Filter => Require(_filter, "the dichoptic filter");

        /// <summary>Covers that could be shown since the start of the app.</summary>
        internal int CoverCount { get; private set; }

        internal static T Require<T>(T value, string name)
            where T : class
        {
            bool isMissing = value is Object unityObject ? unityObject == null : value == null;
            return isMissing ? throw new VerifyException("the app has not provided " + name) : value;
        }

        /// <summary>False only while the scene may still be building the services.</summary>
        internal bool TryConnect()
        {
            if (Services == null)
            {
                Services = FindServices();
                if (Services != null)
                {
                    VerificationLog.Write("app services found after " + DescribeNow());
                    Watch();
                }
                else if (Time.realtimeSinceStartup > ConnectSeconds && !_isFailureReported)
                {
                    _isFailureReported = true;
                    VerificationLog.Write("FAIL no app services after " + DescribeNow() + ", commands that need them will fail");
                }
            }

            if (_covers == null && Services?.Covers != null)
            {
                _covers = Services.Covers;
                _covers.Ready += id => CoverCount++;
            }

            return Services != null || _isFailureReported;
        }

        /// <summary>Tests run beside people who sleep or work. The sound settings of the app stay as they are.</summary>
        internal void KeepSilent()
        {
            if (_isSilent)
            {
                AudioListener.volume = 0f;
                MuteMovie(true);
            }
        }

        internal void SetSilent(bool isSilent)
        {
            _isSilent = isSilent;
            AudioListener.volume = isSilent ? 0f : 1f;
            MuteMovie(isSilent || Playback.IsMuted);
        }

        /// <summary>The whole library in the order of names.</summary>
        internal List<MovieEntry> GetMovies()
        {
            var movies = new List<MovieEntry>();
            MovieQuery everything = default;
            Library.Query(in everything, movies);
            return movies;
        }

        /// <summary>
        /// "#12" is a place in the whole library by name, anything else the id or a unique part of it. Without a text it is the
        /// movie that was played last, or else the first one that has a next episode.
        /// </summary>
        internal MovieEntry FindMovie(string text)
        {
            List<MovieEntry> movies = GetMovies();
            MovieEntry found;
            if (text.Length == 0)
            {
                found = Library.TryGetContinueWatching(out ContinueWatchingInfo info)
                    ? info.Movie
                    : movies.Find(movie => Library.TryGetNeighbor(movie.Id, 1, out _));
                return Require(found, "a movie");
            }

            if (text[0] == '#')
            {
                var index = (int)VerifyText.ToNumber(text.Substring(1));
                return index >= 0 && index < movies.Count
                    ? movies[index]
                    : throw new VerifyException("the library has " + movies.Count + " movies");
            }

            if (Library.TryGet(text, out found))
            {
                return found;
            }

            List<MovieEntry> matches = movies.FindAll(movie => movie.Id.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
            return matches.Count == 1 ? matches[0] : throw new VerifyException(matches.Count + " movies match, one is needed");
        }

        /// <summary>The place in the library instead of the title.</summary>
        internal string Describe(MovieEntry movie)
        {
            return movie == null ? "no movie" : "movie #" + GetMovies().FindIndex(other => other.Id == movie.Id);
        }

        /// <summary>The service keeps its numbers to itself, apart from a line in the log every minute.</summary>
        internal string DescribeCovers()
        {
            VideoThumbnailService service = Require(Services?.Covers, "the cover service");
            return $"in this session {Read("_madeCovers")} made, {Read("_loadedCovers")} read from the folder, {Read("_failures")} movies failed; " +
                   $"{Read("_covers")} in memory, {Read("_files")} in the folder, {Read("_requests")} waiting";

            string Read(string field)
            {
                object value = typeof(VideoThumbnailService).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(service);
                return value is ICollection collection ? collection.Count.ToString(CultureInfo.InvariantCulture) : value?.ToString() ?? "?";
            }
        }

        private static string DescribeNow()
        {
            return VerifyText.Number(Time.realtimeSinceStartup) + " s";
        }

        // The bag is private to whoever holds it, and a check must not force anybody to open it.
        private static AppServices FindServices()
        {
            const BindingFlags anyField = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (MonoBehaviour behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (behaviour == null || behaviour.GetType().Assembly != typeof(AppServices).Assembly)
                {
                    continue;
                }

                foreach (FieldInfo field in behaviour.GetType().GetFields(anyField))
                {
                    // Filled in step by step: without the library it is not finished.
                    if (field.FieldType == typeof(AppServices) && field.GetValue(behaviour) is AppServices services && services.Library != null)
                    {
                        return services;
                    }
                }
            }

            return null;
        }

        private void Watch()
        {
            MediaLibraryService library = Services.Library;
            library.Deleting += OnDeleting;
            library.Changed += ReportLibrary;
            library.StateChanged += ReportLibrary;
            ReportLibrary();
            _picture = Object.FindFirstObjectByType<VideoPlayerRenderTexture>(FindObjectsInactive.Include);
            _player = _picture != null ? _picture.GetComponent<VideoPlayer>() : null;
            _filter = Array.Find(Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None),
                renderer => renderer.sharedMaterial != null && renderer.sharedMaterial.shader.name == FilterShaderName);
        }

        private void ReportLibrary()
        {
            MediaLibraryService library = Services.Library;
            if (!_hasList && library.Count > 0)
            {
                _hasList = true;
                VerificationLog.Write($"first list after {DescribeNow()}: {library.Count} movies");
            }

            if (!_hasScan && library.HasLoaded && !library.IsScanning)
            {
                _hasScan = true;
                VerificationLog.Write($"scan finished after {DescribeNow()}: {library.Count} movies in {library.Folders.Count} folders");
            }
        }

        // The library announces a delete before it touches any file, and does nothing any more once it is disposed. The app then
        // needs a restart, which is a small price for one of the user's own videos.
        private void OnDeleting(MovieEntry movie)
        {
            if (!movie.FileName.StartsWith(TestFilePrefix, StringComparison.Ordinal))
            {
                Services.Library.Dispose();
                VerificationLog.Write("FAIL BLOCKED THE DELETION OF A REAL VIDEO. No file was touched. The library is off until the app restarts");
            }
        }

        private void MuteMovie(bool isMuted)
        {
            if (_player != null && _player.isPrepared && _player.audioOutputMode == VideoAudioOutputMode.Direct)
            {
                for (ushort track = 0; track < _player.controlledAudioTrackCount; track++)
                {
                    if (_player.GetDirectAudioMute(track) != isMuted)
                    {
                        _player.SetDirectAudioMute(track, isMuted);
                    }
                }
            }
        }
    }

    /// <summary>Finds panels and controls the way a person would: only what is visible counts. Places are shares or design pixels, y down.</summary>
    internal static class VerificationUi
    {
        internal const string ControlCenter = "ControlCenterCanvas";
        internal const string Hud = "CinemaHudCanvas";
        internal const string Dialog = "ModalDialogCanvas";
        internal const string Toast = "ToastCanvas";

        /// <summary>The two panels of the arena.</summary>
        internal const string PauseBar = "GaborBarCanvas";
        internal const string Card = "GaborCardCanvas";
        internal const float Opaque = 0.97f;

        private const float Faint = 0.02f;
        private const string TextPrefix = "text:";

        private static readonly string[] PanelNames = { Hud, Toast, ControlCenter, Dialog, PauseBar, Card };
        private static readonly Vector3[] Corners = new Vector3[4];

        internal static List<RectTransform> GetPanels()
        {
            var panels = new List<RectTransform>();
            foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (Array.IndexOf(PanelNames, canvas.name) >= 0 && GetOpacity(canvas) > Faint)
                {
                    panels.Add((RectTransform)canvas.transform);
                }
            }

            panels.Sort((a, b) => Array.IndexOf(PanelNames, a.name).CompareTo(Array.IndexOf(PanelNames, b.name)));
            return panels;
        }

        internal static RectTransform GetPanel(string name)
        {
            return GetPanels().Find(panel => panel.name == name);
        }

        /// <summary>0 for a hidden panel, 1 for one that is completely faded in.</summary>
        internal static float GetOpacity(string name)
        {
            RectTransform panel = GetPanel(name);
            return panel != null ? GetOpacity(panel.GetComponent<Canvas>()) : 0f;
        }

        /// <summary>Product of all canvas groups above.</summary>
        internal static float GetAlpha(Transform transform)
        {
            float alpha = 1f;
            for (Transform current = transform; current != null; current = current.parent)
            {
                if (current.TryGetComponent(out CanvasGroup group) && group.enabled)
                {
                    alpha *= group.alpha;
                }
            }

            return alpha;
        }

        internal static bool IsDrawn(Graphic graphic)
        {
            return graphic.isActiveAndEnabled && !(graphic is NonDrawingGraphic) && graphic.color.a > Faint && !graphic.canvasRenderer.cull;
        }

        internal static string GetPath(Transform transform, Transform panel)
        {
            var path = new StringBuilder(transform.name);
            for (Transform current = transform; current != panel && current.parent != null; current = current.parent)
            {
                path.Insert(0, '/').Insert(0, current.parent.name);
            }

            return path.ToString();
        }

        /// <summary>World position of a point given as a share of width and height, from the top left corner.</summary>
        internal static Vector3 GetPoint(RectTransform rect, float x, float y)
        {
            Rect area = rect.rect;
            return rect.TransformPoint(new Vector3(area.xMin + area.width * x, area.yMax - area.height * y, 0f));
        }

        internal static Rect Measure(RectTransform panel, RectTransform element)
        {
            element.GetWorldCorners(Corners);
            Vector2 a = panel.InverseTransformPoint(Corners[0]);
            Vector2 b = panel.InverseTransformPoint(Corners[2]);
            Vector2 min = Vector2.Min(a, b);
            Vector2 max = Vector2.Max(a, b);
            return new Rect(min.x - panel.rect.xMin, panel.rect.yMax - max.y, max.x - min.x, max.y - min.y);
        }

        internal static GameObject GetHandler(GameObject target)
        {
            return ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
        }

        internal static string GetLabels(Component root)
        {
            return string.Join(" ", Array.ConvertAll(root.GetComponentsInChildren<TMP_Text>(false), text => text.text));
        }

        /// <summary>
        /// Finds the one control with this name or path ("TabTherapy", "Hero*/PlayButton") or with this visible text ("text:取消", "text:继续*").
        /// Several hits need an index: "FavoriteButton [3]" counts them like reading a page.
        /// </summary>
        /// <param name="isForClick">False also finds what cannot be clicked, and then a name stands for exactly the object that has it.</param>
        internal static RectTransform FindControl(string query, bool isForClick, out RectTransform panel)
        {
            string wanted = VerifyText.SplitIndex(query, out int index);
            bool isText = wanted.StartsWith(TextPrefix, StringComparison.Ordinal);
            Regex pattern = isText ? VerifyText.GetTextPattern(wanted.Substring(TextPrefix.Length)) : VerifyText.GetPathPattern(wanted);
            var hits = new List<KeyValuePair<RectTransform, RectTransform>>();
            foreach (RectTransform candidate in GetPanels())
            {
                var found = new List<RectTransform>();
                foreach (RectTransform element in candidate.GetComponentsInChildren<RectTransform>(false))
                {
                    bool isMatch = isText ? ShowsText(element, pattern) : pattern.IsMatch(GetPath(element, candidate));
                    GameObject handler = isMatch && (isForClick || isText) ? GetHandler(element.gameObject) : null;
                    handler = isMatch && !isForClick && handler == null ? element.gameObject : handler;
                    if (handler != null && !found.Contains((RectTransform)handler.transform))
                    {
                        found.Add((RectTransform)handler.transform);
                    }
                }

                found.Sort((a, b) => CompareReadingOrder(Measure(candidate, a), Measure(candidate, b)));
                found.ForEach(hit => hits.Add(new KeyValuePair<RectTransform, RectTransform>(hit, candidate)));
            }

            if (hits.Count == 0)
            {
                throw new VerifyException("nothing visible with this name or text" + (isForClick ? " can be clicked" : string.Empty));
            }

            if (index >= hits.Count || (index < 0 && hits.Count > 1))
            {
                throw new VerifyException($"{hits.Count} controls match, choose with [0] to [{hits.Count - 1}]: " +
                                          string.Join(", ", hits.ConvertAll(hit => GetPath(hit.Key, hit.Value))));
            }

            panel = hits[Mathf.Max(index, 0)].Value;
            return hits[Mathf.Max(index, 0)].Key;
        }

        /// <summary>The list that takes up the most room, for example the movies and not the folders beside them.</summary>
        internal static VirtualScrollList FindList()
        {
            VirtualScrollList largest = null;
            float largestArea = 0f;
            foreach (VirtualScrollList list in Object.FindObjectsByType<VirtualScrollList>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                Vector2 size = ((RectTransform)list.transform).rect.size;
                if (size.x * size.y > largestArea)
                {
                    largestArea = size.x * size.y;
                    largest = list;
                }
            }

            return VerificationApp.Require(largest, "a visible list");
        }

        /// <summary>The name and the state of every movie picture that can be seen now, for example "HeroCover".</summary>
        internal static List<KeyValuePair<string, string>> GetCovers()
        {
            var covers = new List<KeyValuePair<string, string>>();
            foreach (RectTransform panel in GetPanels())
            {
                foreach (UIRoundedImage picture in panel.GetComponentsInChildren<UIRoundedImage>(false))
                {
                    string state = JudgeCover(picture.rectTransform);
                    if (state != null)
                    {
                        covers.Add(new KeyValuePair<string, string>(picture.name, state));
                    }
                }
            }

            return covers;
        }

        /// <summary>
        /// "cover" or "placeholder" for a visible movie picture, null for everything else. MovieCover keeps both on top of each
        /// other and calls the lower one like the upper one with "Placeholder" behind it.
        /// </summary>
        internal static string JudgeCover(RectTransform element)
        {
            Transform below = element.parent != null ? element.parent.Find(element.name + "Placeholder") : null;
            if (below == null || !below.TryGetComponent(out UIRoundedImage placeholder) || !element.TryGetComponent(out UIRoundedImage picture) ||
                (!IsDrawn(placeholder) && !IsDrawn(picture)) || GetAlpha(element) < 0.5f)
            {
                return null;
            }

            // The service destroys textures that no view asks for. The tile would then be white.
            return !picture.enabled ? "placeholder" : picture.Texture != null ? "cover" : "LOST COVER";
        }

        private static bool ShowsText(RectTransform element, Regex pattern)
        {
            return element.TryGetComponent(out TMP_Text text) && IsDrawn(text) && pattern.IsMatch(text.GetParsedText().Trim());
        }

        private static int CompareReadingOrder(Rect a, Rect b)
        {
            int rows = Mathf.RoundToInt(a.center.y / 12f).CompareTo(Mathf.RoundToInt(b.center.y / 12f));
            return rows != 0 ? rows : a.center.x.CompareTo(b.center.x);
        }

        // The canvas of a hidden view can stay active with nothing but an invisible sensor in it.
        private static float GetOpacity(Canvas canvas)
        {
            float opacity = 0f;
            foreach (Graphic graphic in canvas.GetComponentsInChildren<Graphic>(false))
            {
                if (opacity <= Opaque && IsDrawn(graphic))
                {
                    opacity = Mathf.Max(opacity, GetAlpha(graphic.transform));
                }
            }

            return opacity;
        }
    }

    /// <summary>
    /// A controller that is not there. It sends the same events as XRI's input module in the same order: what works here works
    /// with a real ray, and what is covered or dead here is so for the user, too.
    /// </summary>
    internal sealed class VerificationPointer
    {
        private const int PointerId = -7001;
        private const float RayLength = 10f;

        // XRI multiplies the thumbstick by this before it reaches a scroll handler.
        private const float StickFactor = 5f;

        private readonly List<RaycastResult> _hits = new List<RaycastResult>();
        private TrackedDeviceEventData _data;

        /// <summary>The object in front at the end of the ray, or null.</summary>
        internal GameObject Target => _data?.pointerCurrentRaycast.gameObject;

        /// <summary>Points from where a right hand would be to a place on a panel. Sends nothing yet.</summary>
        internal void Aim(Vector3 place, Transform panel)
        {
            EventSystem system = VerificationApp.Require(EventSystem.current, "an event system");
            _data ??= new TrackedDeviceEventData(system)
            {
                pointerId = PointerId,
                button = PointerEventData.InputButton.Left,
                layerMask = ~0,
                rayPoints = new List<Vector3>(2)
            };

            Vector3 head = VerificationApp.Require(Camera.main, "a main camera").transform.position;
            Vector3 hand = head + panel.right * 0.2f - panel.up * 0.3f;
            _data.rayPoints.Clear();
            _data.rayPoints.Add(hand);
            _data.rayPoints.Add(hand + (place - hand).normalized * RayLength);

            // Like XRI: a raycaster that works with screen positions must not answer.
            Vector2 previous = _data.position;
            _data.position = new Vector2(-1f, -1f);
            _hits.Clear();
            system.RaycastAll(_data, _hits);
            _data.pointerCurrentRaycast = _hits.Count > 0 ? _hits[0] : default;
            _data.position = _hits.Count > 0 ? _hits[0].screenPosition : previous;
            _data.delta = _data.position - previous;
        }

        internal string DescribeHits()
        {
            return _hits.Count == 0
                ? "the ray hits nothing"
                : "the ray hits " + string.Join(", ", _hits.GetRange(0, Mathf.Min(_hits.Count, 4)).ConvertAll(hit => hit.gameObject.name));
        }

        /// <summary>Hovers what is in front, or moves on it.</summary>
        internal void Enter()
        {
            Hover(Target);
            foreach (GameObject hovered in _data.hovered)
            {
                ExecuteEvents.Execute(hovered, _data, ExecuteEvents.pointerMoveHandler);
            }
        }

        internal void Leave()
        {
            if (_data != null)
            {
                Hover(null);
            }
        }

        internal void Press()
        {
            GameObject target = Target;
            _data.eligibleForClick = true;
            _data.delta = Vector2.zero;
            _data.dragging = false;
            _data.useDragThreshold = true;
            _data.pressPosition = _data.position;
            _data.pointerPressRaycast = _data.pointerCurrentRaycast;
            GameObject pressed = ExecuteEvents.ExecuteHierarchy(target, _data, ExecuteEvents.pointerDownHandler);
            _data.pointerPress = pressed != null ? pressed : VerificationUi.GetHandler(target);
            _data.rawPointerPress = target;
            _data.clickCount = 1;
            _data.clickTime = Time.unscaledTime;
            _data.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(target);
            if (_data.pointerDrag != null)
            {
                ExecuteEvents.Execute(_data.pointerDrag, _data, ExecuteEvents.initializePotentialDrag);
            }
        }

        internal void Release()
        {
            GameObject pressed = _data.pointerPress;
            ExecuteEvents.Execute(pressed, _data, ExecuteEvents.pointerUpHandler);
            if (pressed != null && pressed == VerificationUi.GetHandler(Target))
            {
                ExecuteEvents.Execute(pressed, _data, ExecuteEvents.pointerClickHandler);
            }

            _data.eligibleForClick = false;
            _data.pointerPress = null;
            _data.rawPointerPress = null;
            _data.pointerDrag = null;
        }

        /// <summary>One frame of thumbstick, each axis between -1 and 1. Right and up are positive.</summary>
        internal void Scroll(Vector2 stick)
        {
            // The action "UI Scroll" of the real controllers inverts x.
            _data.scrollDelta = new Vector2(-stick.x, stick.y) * StickFactor;
            ExecuteEvents.ExecuteHierarchy(ExecuteEvents.GetEventHandler<IScrollHandler>(_data.pointerEnter), _data, ExecuteEvents.scrollHandler);
            _data.scrollDelta = Vector2.zero;
        }

        // Parents that stay below the pointer hear nothing, as with XRI.
        private void Hover(GameObject target)
        {
            for (int i = 0; i < _data.hovered.Count;)
            {
                GameObject hovered = _data.hovered[i];
                if (hovered != null && target != null && target.transform.IsChildOf(hovered.transform))
                {
                    i++;
                    continue;
                }

                _data.hovered.RemoveAt(i);
                ExecuteEvents.Execute(hovered, _data, ExecuteEvents.pointerExitHandler);
            }

            for (Transform current = target != null ? target.transform : null; current != null; current = current.parent)
            {
                if (!_data.hovered.Contains(current.gameObject))
                {
                    _data.hovered.Add(current.gameObject);
                    ExecuteEvents.Execute(current.gameObject, _data, ExecuteEvents.pointerEnterHandler);
                }
            }

            _data.pointerEnter = target;
        }
    }

    /// <summary>
    /// Photographs panels and the scene with a second camera that has nothing to do with the headset. Panels are taken straight
    /// from the front, one design pixel per picture pixel, with the framing of the reference pictures.
    /// </summary>
    internal sealed class VerificationCamera
    {
        private const float WidestView = 66f;

        private static readonly Vector2Int ReferenceSize = new Vector2Int(1480, 950);
        private static readonly Vector2 PanelCentre = new Vector2(740f, 470f);
        private static readonly Vector2 HudTopCentre = new Vector2(740f, 676f);
        private static readonly Color PanelBackground = new Color32(0x07, 0x0A, 0x10, 0xFF);
        private static readonly Color ArenaGrey = new Color32(0x7F, 0x7F, 0x7F, 0xFF);

        private readonly List<Photo> _photos = new List<Photo>();
        private Camera _camera;

        internal struct Shot
        {
            public Vector2Int Pixels;
            public Vector3 Position;
            public Quaternion Rotation;

            /// <summary>Half of the visible height in metres. 0 for a perspective picture.</summary>
            public float HalfHeight;
            public float Far;
            public Color Background;

            /// <summary>In degrees, for a perspective picture. 0 = wide enough for the movie, the HUD below it and the Control Center.</summary>
            public float FieldOfView;

            /// <summary>In the arena there is no movie and no filter.</summary>
            public bool IsArena;

            /// <summary>An even grey can be exactly right.</summary>
            public bool MayBeEmpty;
        }

        /// <summary>A picture, and all that is needed to calculate what it should show.</summary>
        private sealed class Photo
        {
            public string File;
            public Texture2D Pixels;
            public Color Background;
            public bool IsRightEye;
            public bool MayBeEmpty;

            /// <summary>Null when there is no filter to be seen.</summary>
            public FilterValues Filter;
            public int Frame;
            public float Seconds;

            /// <summary>The file with the bare movie of the same frame, if there is one.</summary>
            public string Movie;

            /// <summary>In pixels from the top left: the corners at the top left, top right, bottom right and bottom left of the movie.</summary>
            public Vector2[] Corners;

            /// <summary>How much the left eye sees according to the picture, only for one of the filter alone.</summary>
            public float? Measured;

            public float SeenPercent => Filter == null ? 100f : IsRightEye ? Filter.RightPercent : Filter.LeftPercent;
        }

        /// <summary>The Control Center with everything in front of it: dialog, toast, open menus.</summary>
        internal static Shot FramePanel(CinemaScreenController cinema)
        {
            return FacePlane(cinema.PanelAnchor, UITheme.PanelMetresPerPx, PanelCentre, 0.45f, 0.04f, PanelBackground);
        }

        /// <summary>The HUD, the capsule above it and the movie behind it.</summary>
        internal static Shot FrameHud(CinemaScreenController cinema)
        {
            return FacePlane(cinema.HudAnchor, UITheme.HudMetresPerPx, HudTopCentre, 1f, 1.5f, GetSurroundings());
        }

        /// <summary>What a person in front of the screen sees, without the distortion of the headset.</summary>
        internal static Shot FrameScene(RectTransform movie)
        {
            Vector3 eye = VerificationApp.Require(Camera.main, "a main camera").transform.position;
            return new Shot
            {
                Pixels = new Vector2Int(1600, 1000),
                Position = eye,
                Rotation = Quaternion.LookRotation(VerificationUi.GetPoint(movie, 0.5f, 0.5f) - eye, movie.up),
                Far = 20f,
                Background = GetSurroundings()
            };
        }

        /// <summary>The pause bar or a card of the arena, from the front.</summary>
        internal static Shot FrameCard(RectTransform panel)
        {
            const float Front = 0.45f;
            const int Margin = 40;
            Vector2 size = panel.rect.size;
            float scale = panel.lossyScale.y;
            return new Shot
            {
                Pixels = new Vector2Int(Mathf.RoundToInt(size.x) + 2 * Margin, Mathf.RoundToInt(size.y) + 2 * Margin),
                Position = VerificationUi.GetPoint(panel, 0.5f, 0.5f) - panel.forward * Front,
                Rotation = panel.rotation,
                HalfHeight = (size.y * 0.5f + Margin) * scale,
                Far = Front + 0.04f,
                Background = ArenaGrey,
                IsArena = true
            };
        }

        /// <summary>
        /// The patterns of the arena as the left eye sees them, straight from the front and about as fine as on the headset. It is
        /// an even grey while the right eye trains.
        /// </summary>
        internal static Shot FrameStage()
        {
            GaborStage stage = VerificationApp.Require(Object.FindFirstObjectByType<GaborStage>(), "the stage of the arena");
            return new Shot
            {
                Pixels = new Vector2Int(1600, 1000),
                Position = VerificationApp.Require(Camera.main, "a main camera").transform.position,
                Rotation = stage.transform.rotation,

                // Behind the grey dome.
                Far = 250f,
                Background = ArenaGrey,
                FieldOfView = 36f,
                IsArena = true,
                MayBeEmpty = true
            };
        }

        /// <summary>The movie from edge to edge, taken from so near that the HUD and the Control Center are behind the camera.</summary>
        /// <param name="isFilterOnly">Sees no farther than the filter, which then lies in front of white.</param>
        internal static Shot FrameMovie(VerificationApp app, int width, bool isFilterOnly)
        {
            const float Distance = 0.05f;
            var movie = (RectTransform)app.Picture.transform;
            Vector2 size = Vector2.Scale(movie.rect.size, movie.lossyScale);
            Vector3 middle = VerificationUi.GetPoint(movie, 0.5f, 0.5f);
            float gap = Vector3.Dot(middle - app.Filter.transform.position, movie.forward);
            return new Shot
            {
                Pixels = new Vector2Int(width, Mathf.Max(1, Mathf.RoundToInt(width * size.y / size.x))),
                Position = middle - movie.forward * (gap + Distance),
                Rotation = movie.rotation,
                HalfHeight = size.y * 0.5f,
                Far = Distance + gap * (isFilterOnly ? 0.5f : 4f),
                Background = isFilterOnly ? Color.white : Color.black
            };
        }

        /// <summary>One picture with the filter of one eye. It is written by Develop, which takes too long to do it in between.</summary>
        internal IEnumerator Take(VerificationApp app, Shot shot, bool isRightEye, string fileName, VerifyAnswer answer)
        {
            // The camera has to be there before a frame begins.
            yield return null;
            using (RightEyeScreen screen = isRightEye ? RightEyeScreen.TryShow(app, answer) : null)
            {
                if (isRightEye && screen == null)
                {
                    yield break;
                }

                var target = new RenderTexture(shot.Pixels.x, shot.Pixels.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    antiAliasing = 4
                };
                Camera camera = GetCamera();
                try
                {
                    // Rendered as part of a normal frame: every canvas is then up to date, and URP handles the camera like any other.
                    SetUp(camera, shot, target);
                    camera.gameObject.SetActive(true);
                    yield return new WaitForEndOfFrame();

                    // Whatever moves the blobs does it before a frame is drawn, so this is still what the picture shows.
                    _photos.Add(new Photo
                    {
                        File = fileName + ".png",
                        Pixels = Read(target, shot.Pixels.x, shot.Pixels.y),
                        Background = shot.Background,
                        IsRightEye = isRightEye,
                        MayBeEmpty = shot.MayBeEmpty,
                        Filter = shot.IsArena ? null : new FilterValues(screen?.Material != null ? screen.Material : app.Filter.sharedMaterial),
                        Frame = Time.frameCount,
                        Seconds = Time.unscaledTime,
                        Corners = GetMovieCorners(camera, (RectTransform)app.Picture.transform)
                    });
                }
                finally
                {
                    camera.gameObject.SetActive(false);
                    camera.targetTexture = null;
                    Object.Destroy(target);
                }
            }
        }

        /// <summary>
        /// Small pictures of the movie alone, all from one frame: one for each eye, and one without the filter. A fourth one of a
        /// moment later shows only the filter of the left eye, to measure how much it leaves open.
        /// </summary>
        /// <param name="shares">Gets how much the left eye sees in percent: x measured, y calculated.</param>
        internal IEnumerator TakeMovie(VerificationApp app, int width, string fileName, List<Vector2> shares, VerifyAnswer answer)
        {
            Shot shot = FrameMovie(app, width, false);
            yield return Take(app, shot, false, fileName + "_left", answer);
            Photo left = _photos[_photos.Count - 1];
            left.Movie = fileName + "_movie.png";

            // Still in the frame of the left picture. A camera is no help here, because it would get the filter of the left eye.
            Texture movie = app.Picture.MovieTexture != null ? app.Picture.MovieTexture : Texture2D.blackTexture;
            Material material = RightEyeScreen.CreateMaterial(app);
            _photos.Add(new Photo
            {
                File = fileName + "_right.png",
                Pixels = Draw(movie, material, shot.Pixels.x, shot.Pixels.y),
                Background = shot.Background,
                IsRightEye = true,
                Filter = new FilterValues(material),
                Frame = left.Frame,
                Seconds = left.Seconds,
                Movie = left.Movie,
                Corners = left.Corners
            });
            Object.Destroy(material);
            _photos.Add(new Photo { File = left.Movie, Pixels = Read(movie, shot.Pixels.x, shot.Pixels.y) });

            yield return Take(app, FrameMovie(app, width, true), false, fileName + "_filter", answer);
            Photo filter = _photos[_photos.Count - 1];
            filter.Measured = filter.Filter.MeasureLeftPercent(filter.Pixels.GetPixels32());
            shares.Add(new Vector2(filter.Measured.Value, filter.Filter.LeftPercent));
        }

        /// <summary>Writes the pictures taken since the last time. Returns what is known about each, in JSON.</summary>
        /// <param name="answer">Hears about every picture, and fails when one shows nothing although it should. May be null.</param>
        internal List<string> Develop(VerifyAnswer answer)
        {
            var entries = new List<string>();
            foreach (Photo photo in _photos)
            {
                float content = MakeOpaque(photo.Pixels, photo.Background);
                File.WriteAllBytes(VerificationLog.GetPath(photo.File), photo.Pixels.EncodeToPNG());
                Object.Destroy(photo.Pixels);
                if (photo.Filter != null)
                {
                    entries.Add(DescribePhoto(photo));
                }

                // An eye that is covered completely sees nothing, and that is what its picture has to show.
                bool isEmpty = content < 0.002f;
                answer?.Add($"{photo.File} content {VerifyText.Number(content * 100f, "0")}%");
                if (isEmpty && !photo.MayBeEmpty && photo.SeenPercent > 2f)
                {
                    answer?.Fail("THE PICTURE IS EMPTY");
                }
            }

            _photos.Clear();
            return entries;

            static string DescribePhoto(Photo photo)
            {
                string corners = string.Join(", ", Array.ConvertAll(photo.Corners, corner => FormattableString.Invariant($"[{corner.x:0.##}, {corner.y:0.##}]")));
                return $"  {{\"file\": \"{photo.File}\", \"eye\": \"{(photo.IsRightEye ? "right" : "left")}\", \"frame\": {photo.Frame}, " +
                       $"\"seconds\": {VerifyText.Number(photo.Seconds, "0.000")}, " +
                       (photo.Movie != null ? $"\"movie\": \"{photo.Movie}\", " : string.Empty) +
                       (photo.Measured.HasValue ? $"\"leftSeesPercentMeasured\": {Describe(photo.Measured.Value)}, " : string.Empty) +
                       $"\"movieCorners\": [{corners}], {photo.Filter.Json}}}";
            }

            static string Describe(float percent) => float.IsNaN(percent) ? "null" : VerifyText.Number(percent);
        }

        private static Vector2[] GetMovieCorners(Camera camera, RectTransform movie)
        {
            return new[] { GetCorner(0f, 0f), GetCorner(1f, 0f), GetCorner(1f, 1f), GetCorner(0f, 1f) };

            Vector2 GetCorner(float x, float y)
            {
                Vector2 point = camera.WorldToScreenPoint(VerificationUi.GetPoint(movie, x, y));
                return new Vector2(point.x, camera.pixelHeight - point.y);
            }
        }

        /// <summary>How much there is to see in the movie: the spread of brightness, between 0 and about 0.4. Dark frames count less.</summary>
        internal static float MeasureMovie(Texture movie)
        {
            if (movie == null)
            {
                return 0f;
            }

            Texture2D small = Read(movie, 64, 36);
            Color32[] pixels = small.GetPixels32();
            Object.Destroy(small);
            float sum = 0f;
            float squares = 0f;
            foreach (Color32 pixel in pixels)
            {
                float value = (pixel.r * 0.3f + pixel.g * 0.6f + pixel.b * 0.1f) / 255f;
                sum += value;
                squares += value * value;
            }

            float average = sum / pixels.Length;
            float spread = Mathf.Sqrt(Mathf.Max(0f, squares / pixels.Length - average * average));
            return average > 0.25f ? spread : spread * average;
        }

        private static Shot FacePlane(Transform anchor, float metresPerPixel, Vector2 anchorPixel, float front, float back, Color background)
        {
            float scale = metresPerPixel * Mathf.Abs(VerificationApp.Require(anchor, "the place of the panel").lossyScale.x);
            Vector2 offset = (Vector2)ReferenceSize * 0.5f - anchorPixel;
            return new Shot
            {
                Pixels = ReferenceSize,
                Position = anchor.position + (anchor.right * offset.x - anchor.up * offset.y) * scale - anchor.forward * front,
                Rotation = anchor.rotation,
                HalfHeight = ReferenceSize.y * 0.5f * scale,
                Far = front + back,
                Background = background
            };
        }

        private static Color GetSurroundings()
        {
            Color color = Camera.main != null ? Camera.main.backgroundColor : Color.black;
            color.a = 1f;
            return color;
        }

        private static void SetUp(Camera camera, Shot shot, RenderTexture target)
        {
            bool isFlat = shot.HalfHeight > 0f;
            camera.cullingMask = Camera.main != null ? Camera.main.cullingMask : ~0;
            camera.backgroundColor = shot.Background;
            camera.transform.SetPositionAndRotation(shot.Position, shot.Rotation);
            camera.orthographic = isFlat;
            camera.orthographicSize = isFlat ? shot.HalfHeight : 1f;

            camera.fieldOfView = shot.FieldOfView > 0f ? shot.FieldOfView : WidestView;
            camera.nearClipPlane = isFlat ? 0.001f : 0.05f;
            camera.farClipPlane = shot.Far;
            camera.targetTexture = target;
            camera.aspect = (float)shot.Pixels.x / shot.Pixels.y;
        }

        private Camera GetCamera()
        {
            if (_camera == null)
            {
                // Inactive before the camera exists, so that it never renders to the headset.
                var host = new GameObject("VerificationCamera");
                host.SetActive(false);
                Object.DontDestroyOnLoad(host);
                _camera = host.AddComponent<Camera>();
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.stereoTargetEye = StereoTargetEyeMask.None;
                _camera.useOcclusionCulling = false;
                _camera.allowHDR = false;
                _camera.depth = -50f;
                UniversalAdditionalCameraData data = _camera.GetUniversalAdditionalCameraData();
                data.allowXRRendering = false;
                data.renderPostProcessing = false;
                data.renderShadows = false;
            }

            return _camera;
        }

        // Graphics.Blit does not promise a white vertex colour, and the shader multiplies by it.
        private static Texture2D Draw(Texture movie, Material material, int width, int height)
        {
            RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            GL.Clear(true, true, Color.black);
            GL.PushMatrix();
            GL.LoadOrtho();
            material.mainTexture = movie;
            material.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(Color.white);
            GL.TexCoord2(0f, 0f);
            GL.Vertex3(0f, 0f, 0f);
            GL.TexCoord2(0f, 1f);
            GL.Vertex3(0f, 1f, 0f);
            GL.TexCoord2(1f, 1f);
            GL.Vertex3(1f, 1f, 0f);
            GL.TexCoord2(1f, 0f);
            GL.Vertex3(1f, 0f, 0f);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = previous;
            Texture2D picture = Read(target, width, height);
            RenderTexture.ReleaseTemporary(target);
            return picture;
        }

        // The copy also resolves the samples of a multisampled target.
        private static Texture2D Read(Texture source, int width, int height)
        {
            RenderTexture copy = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(source, copy);
            RenderTexture.active = copy;
            var picture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            picture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(copy);
            return picture;
        }

        // The interface leaves odd alpha values behind. Returns the share of pixels that differ from the background.
        private static float MakeOpaque(Texture2D picture, Color32 background)
        {
            Color32[] pixels = picture.GetPixels32();
            int different = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 pixel = pixels[i];
                int distance = Math.Abs(pixel.r - background.r) + Math.Abs(pixel.g - background.g) + Math.Abs(pixel.b - background.b);
                different += distance > 12 ? 1 : 0;
                pixels[i].a = 255;
            }

            picture.SetPixels32(pixels);
            return (float)different / pixels.Length;
        }
    }

    /// <summary>
    /// Shows the screen the way the right eye sees it. A camera outside the headset always gets the filter of the left eye, so
    /// the picture that the training page draws of the right eye takes the place of the filter, with the filter's own values.
    /// </summary>
    internal sealed class RightEyeScreen : IDisposable
    {
        private readonly Renderer _filter;
        private readonly GameObject _host;

        private RightEyeScreen(VerificationApp app)
        {
            if (!app.Filter.enabled)
            {
                return;
            }

            _filter = app.Filter;
            Material = CreateMaterial(app);
            var screen = (RectTransform)app.Picture.transform;
            _host = new GameObject("VerificationRightEye") { layer = screen.gameObject.layer };
            var image = _host.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = app.Picture.MovieTexture != null ? app.Picture.MovieTexture : Texture2D.blackTexture;
            image.material = Material;

            RectTransform rect = image.rectTransform;
            rect.SetParent(screen, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            // Into the plane of the filter, which is a little in front of the movie.
            rect.position += screen.forward * Vector3.Dot(_filter.transform.position - rect.position, screen.forward);
            _filter.forceRenderingOff = true;
        }

        /// <summary>Null when Clear View has switched the filter off. Both eyes then see the same.</summary>
        internal Material Material { get; }

        /// <summary>Null, with the reason in the answer, when the right eye cannot be shown.</summary>
        internal static RightEyeScreen TryShow(VerificationApp app, VerifyAnswer answer)
        {
            try
            {
                return new RightEyeScreen(app);
            }
            catch (Exception exception)
            {
                answer.Fail("no picture of the right eye: " + exception.Message);
                return null;
            }
        }

        /// <summary>Draws the movie the way the right eye sees it at this moment. The caller destroys it.</summary>
        internal static Material CreateMaterial(VerificationApp app)
        {
            // The app's own picture of this eye always shows the full treatment, even while a warm-up or Clear View makes the filter milder.
            var material = new Material(VerificationApp.Require(app.Therapy.GetPreviewMaterial(AmblyopicEye.Right), "a picture of the right eye"));
            material.CopyMatchingPropertiesFromMaterial(app.Filter.sharedMaterial);
            material.SetFloat("_CornerRadius", 0f);
            return material;
        }

        public void Dispose()
        {
            if (_filter != null)
            {
                _filter.forceRenderingOff = false;
            }

            Object.Destroy(_host);
            Object.Destroy(Material);
        }
    }

    /// <summary>Frame times, garbage and canvas rebuilds over a few seconds. Measuring itself allocates nothing.</summary>
    internal sealed class VerificationPerf
    {
        private const float UsualRefreshRate = 72f;
        private const int ReportedNames = 10;

        private static long _updateStart;

        private readonly Dictionary<Transform, int> _rebuilds = new Dictionary<Transform, int>(1024);
        private IList<ICanvasElement> _queue;
        private int _rebuildCount;

        /// <summary>Scripts of one phase run in no particular order, so the start of the phase itself is marked.</summary>
        internal static void MarkStartOfUpdate()
        {
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            int update = Array.FindIndex(loop.subSystemList, system => system.type == typeof(UnityEngine.PlayerLoop.Update));
            var systems = new List<PlayerLoopSystem>(loop.subSystemList[update].subSystemList);
            systems.Insert(0, new PlayerLoopSystem
            {
                type = typeof(VerificationPerf),
                updateDelegate = () => _updateStart = Stopwatch.GetTimestamp()
            });
            loop.subSystemList[update].subSystemList = systems.ToArray();
            PlayerLoop.SetPlayerLoop(loop);
        }

        /// <param name="eachFrame">Keeps something busy meanwhile, for example the thumbstick over a list. May be null.</param>
        internal IEnumerator Measure(string name, float seconds, Action eachFrame, VerificationApp app, VerifyAnswer answer)
        {
            int capacity = Mathf.CeilToInt(seconds * 150f) + 8;
            var intervals = new float[capacity];
            var work = new float[capacity];
            var heapGrowth = new float[capacity];
            var rebuilds = new float[capacity];
            int count = 0;
            float tick = 1000f / Stopwatch.Frequency;
            var endOfFrame = new WaitForEndOfFrame();
            _rebuilds.Clear();

            // Private to uGUI, and the only place that knows what is built again.
            _queue = typeof(CanvasUpdateRegistry).GetField("m_GraphicRebuildQueue", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(CanvasUpdateRegistry.instance) as IList<ICanvasElement>;

            // Not in every player. The growth of the heap is coarse, but its average is always right.
            ProfilerRecorder recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            bool hasCounter = recorder.Valid;
            double counted = 0.0;
            int covers = app.CoverCount;
            int collections = GC.CollectionCount(0);
            Canvas.preWillRenderCanvases += CountRebuilds;
            try
            {
                yield return endOfFrame;
                long previousStart = _updateStart;
                long end = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
                long heap = GC.GetTotalMemory(false);
                while (count < capacity && Stopwatch.GetTimestamp() < end)
                {
                    _rebuildCount = 0;
                    yield return null;
                    if (_updateStart == previousStart)
                    {
                        // Somebody has replaced the player loop and the mark with it.
                        _updateStart = Stopwatch.GetTimestamp();
                    }

                    eachFrame?.Invoke();
                    yield return endOfFrame;

                    intervals[count] = (_updateStart - previousStart) * tick;
                    work[count] = (Stopwatch.GetTimestamp() - _updateStart) * tick;
                    previousStart = _updateStart;
                    long heapNow = GC.GetTotalMemory(false);
                    heapGrowth[count] = Math.Max(0L, heapNow - heap);
                    heap = heapNow;
                    counted += hasCounter ? recorder.LastValue : 0L;
                    rebuilds[count] = _rebuildCount;
                    count++;
                }
            }
            finally
            {
                Canvas.preWillRenderCanvases -= CountRebuilds;
                recorder.Dispose();
            }

            if (count == 0)
            {
                throw new VerifyException("not a single frame was drawn");
            }

            float refreshRate = GetRefreshRate();
            int slow = 0;
            for (int i = 0; i < count; i++)
            {
                slow += intervals[i] > 1500f / refreshRate ? 1 : 0;
            }

            string counter = hasCounter ? VerifyText.Number(counted / count, "0") : "null";
            var json = new StringBuilder("{\n");
            Add(json, "name", '"' + name + '"');
            Add(json, "frames", count.ToString(CultureInfo.InvariantCulture));
            Add(json, "refreshRateHz", VerifyText.Number(refreshRate));
            Add(json, "frameIntervalMs", Summarize(intervals, count));
            Add(json, "framesLongerThanOneAndAHalf", slow.ToString(CultureInfo.InvariantCulture));
            Add(json, "mainThreadMs", Summarize(work, count));
            Add(json, "heapGrowthBytesPerFrame", Summarize(heapGrowth, count));
            Add(json, "gcAllocatedBytesPerFrame", counter);
            Add(json, "garbageCollections", (GC.CollectionCount(0) - collections).ToString(CultureInfo.InvariantCulture));
            Add(json, "graphicRebuildsPerFrame", _queue != null ? Summarize(rebuilds, count) : "null");
            Add(json, "mostRebuiltPerFrame", DescribeRebuilds(count));
            Add(json, "coversReady", (app.CoverCount - covers).ToString(CultureInfo.InvariantCulture));
            json.Append("  \"panels\": \"").Append(string.Join(" ", VerificationUi.GetPanels().ConvertAll(panel => panel.name))).Append("\"\n}\n");
            VerificationLog.Save(name + ".json", json.ToString());

            // Sorted by Summarize.
            answer.Add($"{name}.json: {count} frames, interval ms p50 {Get(intervals, count, 50f)} p99 {Get(intervals, count, 99f)} " +
                       $"max {Get(intervals, count, 100f)}, {slow} slow; main thread ms p50 {Get(work, count, 50f)} p99 {Get(work, count, 99f)}; " +
                       $"heap grows {VerifyText.Number(Average(heapGrowth, count), "0")} B per frame, counter {counter}; " +
                       $"{VerifyText.Number(Average(rebuilds, count))} rebuilds per frame; {app.CoverCount - covers} covers");
        }

        private static void Add(StringBuilder json, string name, string value)
        {
            json.Append("  \"").Append(name).Append("\": ").Append(value).Append(",\n");
        }

        private static string Get(float[] sorted, int count, float percent)
        {
            return VerifyText.Number(VerifyText.Percentile(sorted, count, percent));
        }

        private static double Average(float[] values, int count)
        {
            double sum = 0.0;
            for (int i = 0; i < count; i++)
            {
                sum += values[i];
            }

            return sum / count;
        }

        // Sorts the values.
        private static string Summarize(float[] values, int count)
        {
            Array.Sort(values, 0, count);
            return $"{{\"avg\": {VerifyText.Number(Average(values, count))}, \"p50\": {Get(values, count, 50f)}, " +
                   $"\"p90\": {Get(values, count, 90f)}, \"p95\": {Get(values, count, 95f)}, \"p99\": {Get(values, count, 99f)}, " +
                   $"\"max\": {Get(values, count, 100f)}}}";
        }

        private static float GetRefreshRate()
        {
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            XRDisplaySubsystem display = displays.Find(candidate => candidate.running);
            return display != null && display.TryGetDisplayRefreshRate(out float rate) && rate > 1f ? rate : UsualRefreshRate;
        }

        // Runs before uGUI works through its queue.
        private void CountRebuilds()
        {
            int count = _queue != null ? _queue.Count : 0;
            _rebuildCount += count;
            for (int i = 0; i < count; i++)
            {
                ICanvasElement element = _queue[i];
                if (element != null && !element.IsDestroyed())
                {
                    _rebuilds.TryGetValue(element.transform, out int seen);
                    _rebuilds[element.transform] = seen + 1;
                }
            }
        }

        private string DescribeRebuilds(int frames)
        {
            var entries = new List<KeyValuePair<Transform, int>>(_rebuilds);
            entries.RemoveAll(entry => entry.Key == null);
            entries.Sort((a, b) => b.Value.CompareTo(a.Value));
            List<string> lines = entries.GetRange(0, Mathf.Min(entries.Count, ReportedNames)).ConvertAll(entry =>
                $"\n    {{\"path\": \"{VerificationUi.GetPath(entry.Key, null)}\", \"count\": {VerifyText.Number((double)entry.Value / frames)}}}");
            return "[" + string.Join(",", lines) + "]";
        }
    }

    /// <summary>Writes the visible interface as text, and marks what a user could stumble over.</summary>
    internal static class VerificationDump
    {
        private const int LongestText = 80;

        /// <summary>Every element with "[x, y, width, height]" in design pixels from the top left corner of its panel.</summary>
        internal static string Describe(List<string> remarks)
        {
            var text = new StringBuilder();
            foreach (RectTransform panel in VerificationUi.GetPanels())
            {
                Describe(panel, panel, 0, text, remarks);
            }

            return text.ToString();
        }

        private static void Describe(RectTransform panel, RectTransform element, int depth, StringBuilder text, List<string> remarks)
        {
            Rect rect = VerificationUi.Measure(panel, element);
            text.Append(' ', depth * 2).Append(element.name)
                .Append(FormattableString.Invariant($" [{rect.x:0.#}, {rect.y:0.#}, {rect.width:0.#}, {rect.height:0.#}]"));
            if (element.TryGetComponent(out CanvasGroup group) && group.alpha < 1f)
            {
                text.Append(" alpha ").Append(VerifyText.Number(group.alpha));
            }

            if (element.TryGetComponent(out UIInteractable control))
            {
                text.Append(' ').Append(control.GetType().Name).Append(control.Interactable ? string.Empty : " DISABLED")
                    .Append(control.IsSelected ? " SELECTED" : string.Empty);
            }

            if (element.TryGetComponent(out Graphic graphic))
            {
                text.Append(graphic is TMP_Text label ? $" {VerifyText.Number(label.fontSize)} px \"{VerifyText.OneLine(label.text, LongestText)}\"" :
                    graphic is Image image && image.sprite != null ? " " + image.sprite.name : string.Empty);
                string cover = VerificationUi.JudgeCover(element);
                text.Append(cover != null ? " " + cover : string.Empty);
                string remark = Judge(panel, graphic, rect);
                if (remark != null)
                {
                    text.Append("  <-- ").Append(remark);
                    remarks.Add(remark + " " + VerificationUi.GetPath(element, panel));
                }
            }

            text.Append('\n');
            foreach (Transform child in element)
            {
                if (child.gameObject.activeSelf && child is RectTransform rectTransform)
                {
                    Describe(panel, rectTransform, depth + 1, text, remarks);
                }
            }
        }

        private static string Judge(RectTransform panel, Graphic graphic, Rect rect)
        {
            if (!VerificationUi.IsDrawn(graphic) || VerificationUi.GetAlpha(graphic.transform) < 0.5f)
            {
                return null;
            }

            // Soft shadows are larger than the panel on purpose, and a mask cuts off what is scrolled away.
            bool mayStickOut = graphic.name.Contains("Halo") || graphic.GetComponentInParent<RectMask2D>() != null;
            Vector2 size = panel.rect.size;
            if (!mayStickOut && (rect.xMin < -1f || rect.yMin < -1f || rect.xMax > size.x + 1f || rect.yMax > size.y + 1f))
            {
                return "OUTSIDE";
            }

            if (graphic is Image image)
            {
                return image.sprite == null && image.name.Contains("Icon") ? "EMPTY ICON" : null;
            }

            if (!(graphic is TMP_Text label) || string.IsNullOrWhiteSpace(label.text) || label.text == "\u200B")
            {
                return null;
            }

            // TMP leaves out a line that is higher than its rectangle, and draws a box for a character that no font has.
            string shown = label.GetParsedText();
            if (string.IsNullOrWhiteSpace(shown))
            {
                return "TEXT NOT DRAWN";
            }

            if (shown.IndexOf('\u25A1') >= 0)
            {
                return "MISSING CHARACTERS";
            }

            bool hasNewEllipsis = shown.IndexOf('\u2026') >= 0 && label.text.IndexOf('\u2026') < 0;
            return hasNewEllipsis || label.isTextOverflowing ? "shortened" : null;
        }
    }

    internal sealed class VerificationCommands
    {
        private const string CommandNames = "wait, ready, state, open, close, hud, play, pause, resume, stop, seek, clearview, type, scroll, " +
                                            "click, hover, covers, dump, snapshot, series, story, perf, sound, gabor";

        // Longer than every fade of the interface.
        private const float FadeSeconds = 0.4f;

        // Tooltips and popovers wait for a ray that rests, and then they fade in. The volume popover ignores a ray that was not
        // somewhere else for a quarter of a second before.
        private const float RestSeconds = 1f;
        private const float ApproachSeconds = 0.35f;
        private const float ApproachPixels = 60f;

        private static readonly Type[] PageTypes =
        {
            typeof(LibraryTabView), typeof(TherapyTabView), typeof(GaborTabView), typeof(CinemaTabView), typeof(ProgressStatsView)
        };

        // Beginnings are dark and ends are credits.
        private static readonly float[] GoodPlaces = { 0.4f, 0.3f, 0.55f, 0.25f, 0.65f };

        private readonly VerificationApp _app;
        private readonly VerificationPointer _pointer = new VerificationPointer();
        private readonly VerificationCamera _camera = new VerificationCamera();
        private readonly VerificationPerf _perf = new VerificationPerf();
        private RectTransform _held;
        private RectTransform _heldPanel;
        private Vector2 _heldPlace;

        internal VerificationCommands(VerificationApp app)
        {
            _app = app;
            Gabor = new VerificationGabor(app);
        }

        internal VerificationGabor Gabor { get; }

        /// <summary>The ray of "hover" stays, so that a picture from the headset itself can show what it does.</summary>
        internal void EndBatch()
        {
            if (_held == null)
            {
                _pointer.Leave();
            }
        }

        /// <summary>Call in every frame: a real ray never stops to report where it is, and the head can move, too.</summary>
        internal void HoldRay()
        {
            if (_held is null)
            {
                return;
            }

            if (_held == null || !_held.gameObject.activeInHierarchy)
            {
                // It is gone, for example with the popover around it.
                ReleasePointer();
                return;
            }

            _pointer.Aim(VerificationUi.GetPoint(_held, _heldPlace.x, _heldPlace.y), _heldPanel);
            _pointer.Enter();
        }

        private void Hold(RectTransform control, RectTransform panel, float x, float y)
        {
            _held = control;
            _heldPanel = panel;
            _heldPlace = new Vector2(x, y);
        }

        private void ReleasePointer()
        {
            _held = null;
            _pointer.Leave();
        }

        /// <summary>Returns null when the command is done at once.</summary>
        internal IEnumerator Execute(VerifyArgs args, VerifyAnswer answer)
        {
            switch (args.Command)
            {
                case "wait":
                    return Pause(args.Number(0, 1f));
                case "ready":
                    return WaitForLibrary(args.Number(0, 60f), answer);
                case "state":
                    answer.Add(DescribeState());
                    return null;
                case "open":
                    return Open(args.Text);
                case "close":
                    return Close();
                case "hud":
                    return ShowHud();
                case "play":
                    return Play(args.Text, answer);
                case "pause":
                    _app.Playback.Pause();
                    answer.Add(DescribePlayback());
                    return null;
                case "resume":
                    return Play(_app.Playback.Current, answer);
                case "stop":
                    _app.Playback.Stop();
                    return null;
                case "seek":
                    return Seek(args.Text, answer);
                case "clearview":
                    SetClearView(IsOn(args), answer);
                    return null;
                case "type":
                    Component front = VerificationUi.GetPanels().FindLast(panel => panel.GetComponentInChildren<UITextField>() != null);
                    VerificationApp.Require(front, "a visible text field").GetComponentInChildren<UITextField>().Input.text = args.Text;
                    return Pause(FadeSeconds);
                case "scroll":
                    return Scroll((int)args.Number(0, 0f), answer);
                case "click":
                    return Click(args.Text, args.Has("force"), answer);
                case "hover":
                    return Hover(args.Text, answer);
                case "covers":
                    return CheckCovers(args.Number(0, 0f), answer);
                case "dump":
                    Dump(args.Value(0, "dump"), answer);
                    return null;
                case "snapshot":
                    return TakePictures(args.Value(0, "snapshot"), answer);
                case "series":
                    return TakeSeries(args, answer);
                case "story":
                    return TellStory(args.Value(0, "story"), args.TextFrom(1), answer);
                case "perf":
                    return MeasurePerformance(args, answer);
                case "sound":
                    _app.SetSilent(!IsOn(args));
                    return null;
                case "gabor":
                    return Gabor.Execute(args, answer);
                default:
                    throw new VerifyException("unknown command. There are: " + CommandNames);
            }
        }

        private static bool IsOn(VerifyArgs args)
        {
            return args.Text switch
            {
                "on" => true,
                "off" => false,
                _ => throw new VerifyException(args.Command + " needs on or off")
            };
        }

        internal static IEnumerator Pause(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
        }

        internal static IEnumerator WaitFor(Func<bool> isDone, float seconds, string complaint)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!isDone())
            {
                if (Time.realtimeSinceStartup > end)
                {
                    throw new VerifyException($"{complaint} after {VerifyText.Number(seconds)} s");
                }

                yield return null;
            }
        }

        private IEnumerator WaitForLibrary(float seconds, VerifyAnswer answer)
        {
            MediaLibraryService library = _app.Library;
            yield return WaitFor(() => library.HasLoaded && !library.IsScanning, seconds, "still scanning");
            answer.Add($"{library.Count} movies in {library.Folders.Count} folders");
        }

        private string DescribeState()
        {
            DichopticController therapy = _app.Therapy;
            string last = !_app.Library.TryGetContinueWatching(out ContinueWatchingInfo info)
                ? "nothing"
                : $"{_app.Describe(info.Movie)} at {VerifyText.Number(info.Record.LastPositionSec)} of " +
                  $"{VerifyText.Number(info.Record.DurationSec)} s{(info.Record.Completed ? ", completed" : string.Empty)}";
            string clearView = !therapy.IsClearViewActive ? "off"
                : therapy.IsClearViewTimed ? VerifyText.Number(therapy.ClearViewRemainingSec) + " s left" : "held";
            return $"{DescribePlayback()}; continue watching: {last}; clear view {clearView}; left share {therapy.LeftSharePercent}%, " +
                   $"trains {therapy.AmblyopicEye}, {(therapy.SmoothMorph ? "drift" : "jump")}; {_app.Library.Count} movies; " +
                   $"{_app.CoverCount} covers; {DescribeSound()}; trained today {_app.Services.Usage?.GetTodaySeconds()} s; panels: {DescribePanels()}; " +
                   (Gabor.IsOpen ? "THE ARENA IS OPEN, see gabor state; " : string.Empty) +
                   new FilterValues(_app.Filter.sharedMaterial);
        }

        private string DescribePlayback()
        {
            MoviePlaybackController playback = _app.Playback;
            string next = playback.IsAutoNextPending ? $", next one in {VerifyText.Number(playback.AutoNextRemainingSec)} s" : string.Empty;
            return $"{_app.Describe(playback.Current)} {playback.State} at {VerifyText.Number(playback.PositionSec)} of " +
                   $"{VerifyText.Number(playback.DurationSec)} s{next}";
        }

        private string DescribeSound()
        {
            MoviePlaybackController playback = _app.Playback;
            return $"volume {VerifyText.Number(playback.Volume * 100.0, "0")}%, mute {(playback.IsMuted ? "on" : "off")}, " +
                   $"speed {VerifyText.Number(playback.PlaybackSpeed)}x";
        }

        private static string DescribePanels()
        {
            List<RectTransform> panels = VerificationUi.GetPanels();
            return panels.Count > 0 ? string.Join(" ", panels.ConvertAll(panel => panel.name)) : "none";
        }

        private IEnumerator Open(string page)
        {
            if (!Enum.TryParse(page, true, out ControlCenterTab tab) || !Enum.IsDefined(typeof(ControlCenterTab), tab))
            {
                throw new VerifyException("pages: " + string.Join(", ", Enum.GetNames(typeof(ControlCenterTab))));
            }

            // Right after the start the panel may still be under construction.
            yield return WaitFor(() => _app.Services?.OpenControlCenter != null, 10f, "there is no Control Center");
            _app.Services.OpenControlCenter(tab);
            yield return WaitFor(() => VerificationUi.GetOpacity(VerificationUi.ControlCenter) > VerificationUi.Opaque, 5f,
                "the Control Center is not visible");
            yield return Pause(FadeSeconds);
            if (Object.FindFirstObjectByType(PageTypes[(int)tab], FindObjectsInactive.Exclude) == null)
            {
                throw new VerifyException("the page is missing, building it must have failed");
            }
        }

        private IEnumerator Close()
        {
            ReleasePointer();
            VerificationApp.Require(_app.Services?.CloseControlCenter, "a way to close the Control Center")();
            yield return WaitFor(() => VerificationUi.GetOpacity(VerificationUi.ControlCenter) <= 0f, 5f, "the Control Center is still visible");
        }

        // The HUD answers to a pointer that enters the picture or moves on it.
        private IEnumerator ShowHud()
        {
            _held = null;
            if (VerificationUi.GetOpacity(VerificationUi.ControlCenter) > 0f)
            {
                yield return Close();
            }

            var picture = (RectTransform)_app.Picture.transform;
            for (int i = 0; i < 3; i++)
            {
                _pointer.Aim(VerificationUi.GetPoint(picture, 0.4f + i * 0.05f, 0.4f), picture);
                _pointer.Enter();
                yield return null;
            }

            yield return WaitFor(() => VerificationUi.GetOpacity(VerificationUi.Hud) > VerificationUi.Opaque, 3f,
                "the HUD is not visible (" + _pointer.DescribeHits() + ")");
        }

        private IEnumerator Play(string movie, VerifyAnswer answer)
        {
            return Play(_app.FindMovie(movie), answer);
        }

        private IEnumerator Play(MovieEntry movie, VerifyAnswer answer)
        {
            MoviePlaybackController playback = _app.Playback;
            playback.PlayMovie(VerificationApp.Require(movie, "a movie to play"));
            yield return WaitFor(() => playback.State == PlaybackState.Error || (playback.IsPlaying && !playback.IsSeeking), 20f, "it does not play");
            double start = playback.PositionSec;
            yield return WaitFor(() => playback.State == PlaybackState.Error || playback.PositionSec > start + 0.2, 10f, "the picture stands still");
            if (playback.State == PlaybackState.Error)
            {
                throw new VerifyException("the movie cannot be played");
            }

            answer.Add($"{DescribePlayback()}, {playback.VideoWidth}x{playback.VideoHeight}, {playback.AudioTrackCount} sound tracks");
        }

        /// <param name="place">"40%", "75" (seconds), "+30", "-10" or "end-8".</param>
        private IEnumerator Seek(string place, VerifyAnswer answer)
        {
            MoviePlaybackController playback = _app.Playback;
            bool isFromEnd = place.StartsWith("end", StringComparison.Ordinal);
            float number = VerifyText.ToNumber((isFromEnd ? place.Substring(3) : place).TrimEnd('%'));
            if (playback.DurationSec <= 0.0)
            {
                throw new VerifyException("no movie is open");
            }

            if (place.EndsWith("%", StringComparison.Ordinal))
            {
                playback.SeekNormalized(number / 100f);
            }
            else if (isFromEnd)
            {
                playback.SeekRelative(playback.DurationSec + number - playback.PositionSec);
            }
            else
            {
                bool isStep = place[0] == '+' || place[0] == '-';
                playback.SeekRelative(isStep ? number : number - playback.PositionSec);
            }

            yield return null;
            yield return WaitFor(() => !playback.IsSeeking, 10f, "the seek does not end");
            answer.Add(DescribePlayback());
        }

        private void SetClearView(bool isOn, VerifyAnswer answer)
        {
            if (isOn)
            {
                _app.Therapy.StartClearView();
            }
            else
            {
                _app.Therapy.StopClearView();
            }

            answer.Add("clear view is " + (_app.Therapy.IsClearViewActive ? "on" : "off"));
        }

        private static IEnumerator Scroll(int index, VerifyAnswer answer)
        {
            VirtualScrollList list = VerificationUi.FindList();
            list.ScrollToIndex(index, true);
            yield return Pause(FadeSeconds);
            answer.Add($"items {list.FirstVisibleIndex} to {list.LastVisibleIndex} of {list.ItemCount}");
        }

        private IEnumerator Click(string query, bool isForced, VerifyAnswer answer)
        {
            _held = null;
            RectTransform control = VerificationUi.FindControl(query, true, out RectTransform panel);
            GameObject target = control.gameObject;
            answer.Add(VerificationUi.GetPath(control, panel));
            if (panel.name == VerificationUi.Dialog &&
                VerifyText.IsForbidden(VerificationUi.GetLabels(panel), VerificationUi.GetLabels(control), VerificationApp.TestFilePrefix))
            {
                throw new VerifyException("refused: this could delete a real video");
            }

            if (target.TryGetComponent(out UIInteractable interactable) && !interactable.Interactable)
            {
                throw new VerifyException("it is disabled");
            }

            // "...Outside" is the area around a popover, and its middle is the corner of the popover.
            float middle = control.name.EndsWith("Outside", StringComparison.Ordinal) ? 0.45f : 0.5f;

            // What is still fading in does not answer yet. A person is slower than that.
            float end = Time.realtimeSinceStartup + 1f;
            while (!IsReached() && Time.realtimeSinceStartup < end)
            {
                yield return null;
            }

            if (IsReached())
            {
                _pointer.Enter();
                yield return Pause(0.15f);
                _pointer.Press();
                yield return Pause(0.1f);
                _pointer.Release();
                _pointer.Leave();
            }
            else if (isForced)
            {
                answer.Add("CLICKED WITHOUT THE RAY, " + _pointer.DescribeHits());
                ExecuteEvents.Execute(target, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            }
            else
            {
                throw new VerifyException("a controller cannot reach it: " + _pointer.DescribeHits());
            }

            yield return Pause(FadeSeconds);

            bool IsReached()
            {
                _pointer.Aim(VerificationUi.GetPoint(control, middle, middle), panel);
                return _pointer.Target != null && VerificationUi.GetHandler(_pointer.Target) == target;
            }
        }

        // "hover HudScrubBar 0.7 0.5" leaves the ray there until the next "hover", "click", "hud" or "close". "hover none" takes it away.
        private IEnumerator Hover(string text, VerifyAnswer answer)
        {
            if (text == "none")
            {
                ReleasePointer();
                yield return Pause(FadeSeconds);
                yield break;
            }

            string query = VerifyText.SplitPlace(text, out float x, out float y);
            _held = null;
            RectTransform control = VerificationUi.FindControl(query, false, out RectTransform panel);
            answer.Add(VerificationUi.GetPath(control, panel));
            GameObject owner = ExecuteEvents.GetEventHandler<IPointerEnterHandler>(control.gameObject);
            float end = Time.realtimeSinceStartup + 1f;
            while (!IsReached() && Time.realtimeSinceStartup < end)
            {
                yield return null;
            }

            if (!IsReached())
            {
                throw new VerifyException("a controller cannot reach it: " + _pointer.DescribeHits());
            }

            // From the side, like a hand. The HUD stays for a ray that moves, but not for one that was always there.
            float side = panel.InverseTransformPoint(VerificationUi.GetPoint(control, x, y)).x > panel.rect.center.x ? -1f : 1f;
            Hold(control, panel, x + side * ApproachPixels / Mathf.Max(control.rect.width, 1f), y);
            yield return Pause(ApproachSeconds);
            Hold(control, panel, x, y);
            yield return Pause(RestSeconds);
            answer.Add(_pointer.DescribeHits());

            // A label does not stop the ray, but the control below it answers for both.
            bool IsReached()
            {
                _pointer.Aim(VerificationUi.GetPoint(control, x, y), panel);
                GameObject target = _pointer.Target;
                return target != null && (target.transform.IsChildOf(control) ||
                                          (owner != null && owner == ExecuteEvents.GetEventHandler<IPointerEnterHandler>(target)));
            }
        }

        private static void Dump(string name, VerifyAnswer answer)
        {
            var remarks = new List<string>();
            string file = VerifyText.ToFileName(name) + ".txt";
            VerificationLog.Save(file, VerificationDump.Describe(remarks));
            answer.Add($"{file}: {remarks.Count} remarks{(remarks.Count > 0 ? ": " : string.Empty)}" +
                       string.Join(", ", remarks.GetRange(0, Mathf.Min(remarks.Count, 8))));
        }

        private IEnumerator TakePictures(string name, VerifyAnswer answer)
        {
            string file = VerifyText.ToFileName(name);
            if (Gabor.IsOpen)
            {
                yield return TakeArena(name, file, answer);
                yield break;
            }

            bool isPanelOpen = VerificationUi.GetOpacity(VerificationUi.ControlCenter) > 0f;
            if (isPanelOpen)
            {
                yield return _camera.Take(_app, VerificationCamera.FramePanel(_app.Cinema), false, file + "_panel", answer);
            }
            else
            {
                // The eye that is covered less sees the movie. The other one may have nothing but black there.
                yield return _camera.Take(_app, VerificationCamera.FrameHud(_app.Cinema), _app.Therapy.LeftSharePercent < 50, file + "_hud", answer);
            }

            Dump(name, answer);
            VerificationCamera.Shot scene = VerificationCamera.FrameScene((RectTransform)_app.Picture.transform);
            yield return _camera.Take(_app, scene, false, file + "_left", answer);
            answer.Add(new FilterValues(_app.Filter.sharedMaterial).ToString());
            yield return _camera.Take(_app, scene, true, file + "_right", answer);
            SavePictures(file + "_filter.json", _camera.Develop(answer));
        }

        // No picture of the right eye: that one needs the filter, and the arena has stowed it away.
        private IEnumerator TakeArena(string name, string file, VerifyAnswer answer)
        {
            RectTransform panel = VerificationUi.GetPanels().FindLast(candidate => candidate.name == VerificationUi.PauseBar || candidate.name == VerificationUi.Card);
            if (panel != null)
            {
                yield return _camera.Take(_app, VerificationCamera.FrameCard(panel), false, file + "_panel", answer);
            }

            Dump(name, answer);
            yield return _camera.Take(_app, VerificationCamera.FrameStage(), false, file + "_left", answer);
            _camera.Develop(answer);
        }

        // "series NAME 10 5 480": ten times every five seconds, 480 pixels wide.
        private IEnumerator TakeSeries(VerifyArgs args, VerifyAnswer answer)
        {
            string file = VerifyText.ToFileName(args.Value(0, "series"));
            int count = Mathf.Max(1, (int)args.Number(1, 10f));
            float seconds = args.Number(2, 5f);
            var width = (int)args.Number(3, 480f);
            var entries = new List<string>();
            var shares = new List<Vector2>();
            float start = Time.realtimeSinceStartup;
            for (int i = 0; i < count; i++)
            {
                yield return Pause(Mathf.Max(0f, start + i * seconds - Time.realtimeSinceStartup));
                string number = (i + 1).ToString("00", CultureInfo.InvariantCulture);
                yield return _camera.TakeMovie(_app, width, file + "_" + number, shares, answer);
                entries.AddRange(_camera.Develop(null));
            }

            SavePictures(file + "_series.json", entries);
            shares.RemoveAll(share => float.IsNaN(share.x));
            if (shares.Count == 0)
            {
                answer.Add($"{file}_series.json: {count} times both eyes; the filter has no contrast, so nothing could be measured");
                yield break;
            }

            shares.Sort((a, b) => a.x.CompareTo(b.x));
            float difference = 0f;
            shares.ForEach(share => difference = Mathf.Max(difference, Mathf.Abs(share.x - share.y)));
            answer.Add($"{file}_series.json: {count} times both eyes; measured, the left eye sees {VerifyText.Number(shares[0].x, "0.0")}% to " +
                       $"{VerifyText.Number(shares[shares.Count - 1].x, "0.0")}% of the movie, in the middle " +
                       $"{VerifyText.Number(shares[shares.Count / 2].x, "0.0")}%, and less than 2% {shares.FindAll(share => share.x < 2f).Count} times; " +
                       $"the calculation differs by up to {VerifyText.Number(difference, "0.0")} points");
        }

        private static void SavePictures(string fileName, List<string> entries)
        {
            VerificationLog.Save(fileName, "[\n" + string.Join(",\n", entries) + "\n]\n");
        }

        // The three pictures the user wants to see. The first one needs a movie that was left in the middle, so it begins with that.
        private IEnumerator TellStory(string name, string movie, VerifyAnswer answer)
        {
            MoviePlaybackController playback = _app.Playback;
            yield return WaitForLibrary(60f, answer);
            MovieEntry chosen = _app.FindMovie(movie);
            yield return Play(chosen, answer);
            yield return FindGoodPlace();
            playback.Stop();

            yield return Open(nameof(ControlCenterTab.Library));
            yield return CheckCovers(60f, answer);
            yield return TakePictures(name + "_1_library", answer);

            yield return Play(chosen, answer);
            yield return Open(nameof(ControlCenterTab.Therapy));
            yield return WaitForQuietToast();
            yield return TakePictures(name + "_2_training", answer);

            yield return Close();
            yield return WaitForQuietToast();
            yield return ShowHud();
            yield return TakePictures(name + "_3_hud", answer);
            playback.Pause();
        }

        // A dark frame would say nothing about the filter.
        private IEnumerator FindGoodPlace()
        {
            MoviePlaybackController playback = _app.Playback;
            float best = -1f;
            float bestPlace = GoodPlaces[0];
            foreach (float place in GoodPlaces)
            {
                yield return SeekAndWait(place);
                float richness = VerificationCamera.MeasureMovie(_app.Picture.MovieTexture);
                if (richness > 0.2f)
                {
                    yield break;
                }

                if (richness > best)
                {
                    best = richness;
                    bestPlace = place;
                }
            }

            yield return SeekAndWait(bestPlace);

            IEnumerator SeekAndWait(float place)
            {
                playback.SeekNormalized(place);
                yield return null;
                yield return WaitFor(() => !playback.IsSeeking, 10f, "the seek does not end");
                yield return Pause(FadeSeconds);
            }
        }

        // Waits until every movie picture on screen is a frame of its movie, and fails when one is still a placeholder.
        private IEnumerator CheckCovers(float longest, VerifyAnswer answer)
        {
            float end = Time.realtimeSinceStartup + longest;
            List<KeyValuePair<string, string>> covers = VerificationUi.GetCovers();
            while ((covers.Count == 0 || covers.Exists(IsMissing)) && Time.realtimeSinceStartup < end)
            {
                yield return Pause(0.2f);
                covers = VerificationUi.GetCovers();
            }

            List<KeyValuePair<string, string>> missing = covers.FindAll(IsMissing);
            answer.Add($"{covers.Count - missing.Count} of {covers.Count} visible movies have a cover; {_app.DescribeCovers()}");
            if (covers.Count == 0 || missing.Count > 0)
            {
                answer.Fail(covers.Count == 0 ? "no movie is visible" : string.Join(", ", missing.ConvertAll(cover => cover.Key + " " + cover.Value)));
            }

            static bool IsMissing(KeyValuePair<string, string> cover) => cover.Value != "cover";
        }

        // "Continued at 12:30" would cover the picture for a few seconds.
        private static IEnumerator WaitForQuietToast()
        {
            yield return Pause(FadeSeconds);
            float end = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < end && VerificationUi.GetOpacity(VerificationUi.Toast) > 0f)
            {
                yield return null;
            }
        }

        private IEnumerator MeasurePerformance(VerifyArgs args, VerifyAnswer answer)
        {
            Action eachFrame = null;
            if (args.Has("stick"))
            {
                ReleasePointer();
                Vector2 stick = args.Pair("stick");
                var list = (RectTransform)VerificationUi.FindList().transform;
                eachFrame = () =>
                {
                    _pointer.Aim(VerificationUi.GetPoint(list, 0.4f, 0.5f), list);
                    _pointer.Enter();
                    _pointer.Scroll(stick);
                };
            }

            yield return _perf.Measure(VerifyText.ToFileName(args.Value(1, "perf")), args.Number(0, 10f), eachFrame, _app, answer);
            _pointer.Leave();
        }
    }
}
#endif
