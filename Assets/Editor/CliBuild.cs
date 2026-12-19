using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AmblyoBye.EditorTools
{
    /// <summary>
    /// Builds an APK from the command line, without changing any project setting:
    /// <code>
    /// Unity -batchmode -nographics -quit -projectPath DIR -buildTarget Android -logFile LOG
    ///       -executeMethod AmblyoBye.EditorTools.CliBuild.BuildAndroid              (the app for the user)
    ///       -executeMethod AmblyoBye.EditorTools.CliBuild.BuildAndroidVerification  (the app plus the test hook)
    ///       [-apkPath Builds/Other.apk] [-extraDefines "FOO;BAR"]
    /// </code>
    /// Exit code 0: APK written. 1: the build failed. 2: wrong arguments or project state, nothing was built.
    /// </summary>
    public static class CliBuild
    {
        private const string ScenePath = "Assets/Scenes/DichopticMovieScene.unity";
        private const string ReleaseApkPath = "Builds/AmblyoBye-upgraded.apk";
        private const string VerificationApkPath = "Builds/AmblyoBye-verify.apk";
        private const string VerificationDefine = "AMBLYOBYE_VERIFY";
        private const string ApkPathArgument = "-apkPath";
        private const string ExtraDefinesArgument = "-extraDefines";

        private const int ExitSuccess = 0;
        private const int ExitBuildFailed = 1;
        private const int ExitBadRequest = 2;

        private const int MaxReportedErrors = 20;
        private const int MaxErrorLength = 2000;

        /// <summary>True while the verification APK is being built, for <see cref="QuestManifestPostprocessor"/>.</summary>
        public static bool IsVerificationBuild { get; private set; }

        public static void BuildAndroid()
        {
            Run(ReleaseApkPath);
        }

        /// <summary>
        /// Same package, version and signature as the release, so either APK installs over the other. The define only
        /// exists for this one build: it switches on the test hook for checks on the device.
        /// </summary>
        public static void BuildAndroidVerification()
        {
            IsVerificationBuild = true;
            try
            {
                Run(VerificationApkPath, VerificationDefine);
            }
            finally
            {
                IsVerificationBuild = false;
            }
        }

        private static void Run(string defaultApkPath, params string[] defines)
        {
            int exitCode;
            try
            {
                exitCode = Build(Environment.GetCommandLineArgs(), defaultApkPath, defines);
            }
            catch (ArgumentException exception)
            {
                Print(LogType.Error, $"[CliBuild] NOT STARTED: {exception.Message}");
                exitCode = ExitBadRequest;
            }
            catch (Exception exception)
            {
                Print(LogType.Error, $"[CliBuild] FAILED with an exception: {exception}");
                exitCode = ExitBuildFailed;
            }

            // Never close an Editor somebody is working in.
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(exitCode);
            }
        }

        private static int Build(string[] arguments, string defaultApkPath, string[] defines)
        {
            string apkPath = ResolveApkPath(ReadArgument(arguments, ApkPathArgument) ?? defaultApkPath);
            string[] extraDefines = defines.Union(ParseDefines(ReadArgument(arguments, ExtraDefinesArgument))).ToArray();

            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                // Without a valid licence Unity does not register the platform and silently ignores '-buildTarget Android'.
                throw new ArgumentException("this Editor cannot build for Android: the Android module is not installed, or " +
                                            "the Unity licence has expired (open Unity Hub while signed in to renew it).");
            }

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                // Switching here would be persistent and needs a domain reload.
                throw new ArgumentException(
                    $"the active build target is {EditorUserBuildSettings.activeBuildTarget}; add '-buildTarget Android'.");
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                throw new ArgumentException($"the scene {ScenePath} does not exist.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(apkPath));

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = apkPath,
                targetGroup = BuildTargetGroup.Android,
                target = BuildTarget.Android,
                // No Development flag = release build, whatever the Build window says. The data is packed as it is there.
                options = BuildOptions.CompressWithLz4HC,
                extraScriptingDefines = extraDefines
            };

            Print(LogType.Log, $"[CliBuild] Building {apkPath}\n" + DescribeConfiguration(extraDefines));

            DateTime startedUtc = DateTime.UtcNow;
            BuildReport report = BuildApk(options);
            return Summarize(report, apkPath, startedUtc);
        }

        /// <summary>The only Editor settings that can turn an APK build into something else are forced and put back.</summary>
        private static BuildReport BuildApk(BuildPlayerOptions options)
        {
            bool exportProject = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            bool buildAppBundle = EditorUserBuildSettings.buildAppBundle;
            try
            {
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                EditorUserBuildSettings.buildAppBundle = false;
                return BuildPipeline.BuildPlayer(options);
            }
            finally
            {
                EditorUserBuildSettings.exportAsGoogleAndroidProject = exportProject;
                EditorUserBuildSettings.buildAppBundle = buildAppBundle;
            }
        }

        private static int Summarize(BuildReport report, string apkPath, DateTime startedUtc)
        {
            BuildSummary summary = report.summary;
            FileInfo apk = new FileInfo(apkPath);
            bool isFresh = apk.Exists && apk.LastWriteTimeUtc >= startedUtc.AddSeconds(-2.0);
            bool succeeded = summary.result == BuildResult.Succeeded && isFresh;

            StringBuilder text = new StringBuilder();
            text.AppendLine($"[CliBuild] {(succeeded ? "SUCCEEDED" : "FAILED")} after {summary.totalTime.TotalSeconds:F0} s " +
                            $"(result {summary.result}, {summary.totalErrors} errors, {summary.totalWarnings} warnings)");

            if (isFresh)
            {
                text.AppendLine($"[CliBuild] APK: {apkPath} ({apk.Length / (1024.0 * 1024.0):F1} MiB)");
            }
            else if (apk.Exists)
            {
                text.AppendLine($"[CliBuild] No APK was written. {apkPath} is an OLD file from {apk.LastWriteTime:yyyy-MM-dd HH:mm}.");
            }
            else
            {
                text.AppendLine("[CliBuild] No APK was written.");
            }

            AppendErrors(text, report);
            Print(succeeded ? LogType.Log : LogType.Error, text.ToString().TrimEnd());
            return succeeded ? ExitSuccess : ExitBuildFailed;
        }

        private static void AppendErrors(StringBuilder text, BuildReport report)
        {
            HashSet<string> seen = new HashSet<string>();
            foreach (BuildStep step in report.steps)
            {
                foreach (BuildStepMessage message in step.messages)
                {
                    bool isError = message.type == LogType.Error || message.type == LogType.Exception || message.type == LogType.Assert;
                    if (!isError || !seen.Add(message.content))
                    {
                        continue;
                    }

                    if (seen.Count > MaxReportedErrors)
                    {
                        text.AppendLine("[CliBuild] ... more errors in the log above.");
                        return;
                    }

                    string content = message.content.Length > MaxErrorLength
                        ? message.content.Substring(0, MaxErrorLength) + " ..."
                        : message.content;
                    text.AppendLine($"[CliBuild] Error in step '{step.name}': {content}");
                }
            }
        }

        private static string DescribeConfiguration(string[] extraDefines)
        {
            return $"[CliBuild] package {PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android)}, " +
                   $"version {PlayerSettings.bundleVersion} ({PlayerSettings.Android.bundleVersionCode}), " +
                   $"{PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android)} {PlayerSettings.Android.targetArchitectures}, " +
                   $"entry {PlayerSettings.Android.applicationEntry}, " +
                   $"signing {(PlayerSettings.Android.useCustomKeystore ? PlayerSettings.Android.keystoreName : "debug keystore")}, " +
                   $"extra defines {(extraDefines.Length > 0 ? string.Join(";", extraDefines) : "none")}";
        }

        private static string ResolveApkPath(string path)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string fullPath = Path.GetFullPath(Path.Combine(projectRoot, path));
            if (!string.Equals(Path.GetExtension(fullPath), ".apk", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"{ApkPathArgument} must name an .apk file, got '{path}'.");
            }

            return fullPath;
        }

        private static string[] ParseDefines(string value)
        {
            if (value == null)
            {
                return Array.Empty<string>();
            }

            string[] defines = value.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string define in defines)
            {
                if (!Regex.IsMatch(define, "^[A-Za-z_][A-Za-z0-9_]*$"))
                {
                    throw new ArgumentException($"'{define}' in {ExtraDefinesArgument} is not a valid scripting define.");
                }
            }

            return defines;
        }

        private static string ReadArgument(string[] arguments, string name)
        {
            int index = Array.FindIndex(arguments, argument => string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return null;
            }

            if (index + 1 >= arguments.Length || arguments[index + 1].StartsWith("-", StringComparison.Ordinal))
            {
                throw new ArgumentException($"{name} needs a value.");
            }

            return arguments[index + 1];
        }

        private static void Print(LogType type, string message)
        {
            Debug.LogFormat(type, LogOption.NoStacktrace, null, "{0}", message);
        }
    }
}
