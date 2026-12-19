using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;

namespace AmblyoBye.EditorTools
{
    /// <summary>
    /// Declares that the app can use the Quest system keyboard as an overlay. Horizon OS never shows its keyboard
    /// in an immersive app whose manifest lacks this feature, which would leave the search box without any input.
    /// <para>
    /// The verification APK also declares hand tracking: it is driven by its test hook, and without this entry
    /// Horizon OS does not start an app while no controller is awake. The release needs its controllers.
    /// </para>
    /// </summary>
    public sealed class QuestManifestPostprocessor : IPostGenerateGradleAndroidProject
    {
        private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
        private const string FeatureTag = "uses-feature";
        private const string PermissionTag = "uses-permission";
        private const string KeyboardFeature = "oculus.software.overlay_keyboard";
        private const string HandTrackingFeature = "oculus.software.handtracking";
        private const string HandTrackingPermission = "com.oculus.permission.HAND_TRACKING";

        // Runs after XR Management (1), OpenXR (1 and 2) and XR Hands, which load and save the same manifest.
        public int callbackOrder => 100;

        /// <param name="path">
        /// The unityLibrary module. The launcher module depends on it for the Activity and the GameActivity entry
        /// point alike, so Gradle always merges this manifest into the one that ships in the APK.
        /// </param>
        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifestPath))
            {
                throw new BuildFailedException($"Cannot declare {KeyboardFeature}: {manifestPath} does not exist.");
            }

            XmlDocument document = new XmlDocument { PreserveWhitespace = true };
            document.Load(manifestPath);

            if (!Update(document.DocumentElement))
            {
                return;
            }

            // XmlDocument.Save(path) would add a byte order mark.
            using (StreamWriter writer = new StreamWriter(manifestPath, false, new UTF8Encoding(false)))
            {
                document.Save(writer);
            }
        }

        /// <returns>True when something changed.</returns>
        private static bool Update(XmlElement manifest)
        {
            bool isChanged = AddOptionalFeature(manifest, KeyboardFeature);

            if (CliBuild.IsVerificationBuild)
            {
                isChanged |= AddOptionalFeature(manifest, HandTrackingFeature);
            }
            else if (Find(manifest, PermissionTag, HandTrackingPermission) == null)
            {
                // Unity keeps this file until its own inputs change, so the entry of a verification build may still be in
                // it. Next to the permission it would be from XR Hands, for an app that really uses hands.
                isChanged |= RemoveFeature(manifest, HandTrackingFeature);
            }

            return isChanged;
        }

        /// <returns>False when the feature is already declared, with whatever "required" value it has.</returns>
        private static bool AddOptionalFeature(XmlElement manifest, string name)
        {
            if (Find(manifest, FeatureTag, name) != null)
            {
                return false;
            }

            XmlElement feature = manifest.OwnerDocument.CreateElement(FeatureTag);
            AppendAndroidAttribute(feature, "name", name);
            AppendAndroidAttribute(feature, "required", "false");

            // Placed right behind the last <uses-feature> (or first in the file) with the same indentation.
            XmlNode anchor = manifest.ChildNodes.OfType<XmlElement>().LastOrDefault(element => element.Name == FeatureTag);
            XmlNode indentation = anchor != null ? anchor.PreviousSibling : manifest.FirstChild;
            manifest.InsertAfter(feature, anchor);
            if (indentation is XmlWhitespace)
            {
                manifest.InsertBefore(indentation.CloneNode(false), feature);
            }

            Debug.Log($"[QuestManifest] Added {name}");
            return true;
        }

        private static bool RemoveFeature(XmlElement manifest, string name)
        {
            XmlElement feature = Find(manifest, FeatureTag, name);
            if (feature == null)
            {
                return false;
            }

            if (feature.PreviousSibling is XmlWhitespace indentation)
            {
                manifest.RemoveChild(indentation);
            }

            manifest.RemoveChild(feature);
            Debug.Log($"[QuestManifest] Removed {name}");
            return true;
        }

        private static XmlElement Find(XmlElement manifest, string tag, string name)
        {
            return manifest.ChildNodes.OfType<XmlElement>().FirstOrDefault(
                element => element.Name == tag && element.GetAttribute("name", AndroidNamespace) == name);
        }

        private static void AppendAndroidAttribute(XmlElement element, string name, string value)
        {
            XmlAttribute attribute = element.OwnerDocument.CreateAttribute("android", name, AndroidNamespace);
            attribute.Value = value;
            element.Attributes.Append(attribute);
        }
    }
}
