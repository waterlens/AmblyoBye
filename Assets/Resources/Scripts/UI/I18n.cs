using System;
using System.Collections.Generic;
using AmblyoBye.Core;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>A text in both interface languages, written where it is used.</summary>
    public readonly struct LocText
    {
        public readonly string Zh;
        public readonly string En;

        public LocText(string zh, string en)
        {
            Zh = zh;
            En = en;
        }

        public string Value => I18n.T(Zh, En);
    }

    public static class I18n
    {
        private static readonly Dictionary<TMP_Text, LocText> Bindings = new Dictionary<TMP_Text, LocText>(128);
        private static readonly List<TMP_Text> Scratch = new List<TMP_Text>();
        private static bool _isLoaded;
        private static bool _isChinese = true;
        private static int _pruneAt = 512;

        /// <summary>Raised after every bound label was updated.</summary>
        public static event Action LanguageChanged;

        public static bool IsChinese
        {
            get
            {
                EnsureLoaded();
                return _isChinese;
            }
        }

        public static void SetLanguage(UiLanguage language)
        {
            EnsureLoaded();
            AppSettingsStore.Shared.Language = language;
            Apply(language == UiLanguage.Chinese);
        }

        public static string T(string zh, string en)
        {
            return (IsChinese ? zh : en) ?? string.Empty;
        }

        /// <summary>Keeps a label localized until it is bound again, unbound or destroyed.</summary>
        public static void Bind(TMP_Text label, LocText text)
        {
            if (label == null)
            {
                return;
            }

            if (Bindings.Count >= _pruneAt)
            {
                Prune();
            }

            Bindings[label] = text;
            Write(label, text);
        }

        public static void Unbind(TMP_Text label)
        {
            if (!ReferenceEquals(label, null))
            {
                Bindings.Remove(label);
            }
        }

        private static void Write(TMP_Text label, LocText text)
        {
            string value = text.Value;
            DynamicFontLoader.RequestGlyphs(value);
            UIFormat.Forget(label);
            label.richText = true;
            label.text = value;
        }

        private static void EnsureLoaded()
        {
            if (_isLoaded)
            {
                return;
            }

            _isLoaded = true;
            AppSettingsStore settings = AppSettingsStore.Shared;
            _isChinese = settings.Language == UiLanguage.Chinese;

            // Follows direct changes of the store as well.
            settings.Changed += OnSettingsChanged;
        }

        private static void OnSettingsChanged()
        {
            Apply(AppSettingsStore.Shared.Language == UiLanguage.Chinese);
        }

        private static void Apply(bool isChinese)
        {
            if (_isChinese == isChinese)
            {
                return;
            }

            _isChinese = isChinese;
            Prune();

            // A copy, because a label may be bound again while its neighbours change.
            Scratch.Clear();
            Scratch.AddRange(Bindings.Keys);
            for (int i = 0; i < Scratch.Count; i++)
            {
                if (Scratch[i] != null && Bindings.TryGetValue(Scratch[i], out LocText text))
                {
                    Write(Scratch[i], text);
                }
            }

            Scratch.Clear();
            RaiseLanguageChanged();
        }

        private static void RaiseLanguageChanged()
        {
            if (LanguageChanged == null)
            {
                return;
            }

            foreach (Delegate handler in LanguageChanged.GetInvocationList())
            {
                // One failing view must not leave the others in the old language.
                try
                {
                    ((Action)handler)();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }

        private static void Prune()
        {
            Scratch.Clear();
            foreach (TMP_Text label in Bindings.Keys)
            {
                if (label == null)
                {
                    Scratch.Add(label);
                }
            }

            for (int i = 0; i < Scratch.Count; i++)
            {
                Bindings.Remove(Scratch[i]);
            }

            Scratch.Clear();
            _pruneAt = Mathf.Max(512, Bindings.Count * 2);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Bindings.Clear();
            LanguageChanged = null;
            _isLoaded = false;
            _isChinese = true;
        }
    }
}
