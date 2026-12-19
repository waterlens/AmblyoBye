using System;
using AmblyoBye.UI;
using UnityEngine;
using UnityEngine.XR;

namespace AmblyoBye.Gabor
{
    // The soft tones of a trial and the light tap after a wrong answer. Every tone has its own source and is made once, so
    // playing one costs nothing and never cuts off another.
    internal sealed class GaborSignals : MonoBehaviour
    {
        private const float TapAmplitude = 0.15f;
        private const float TapSeconds = 0.04f;

        private readonly AudioSource[] _sources = new AudioSource[5];
        private bool _hasFailed;

        public static GaborSignals Create(Transform parent)
        {
            var host = new GameObject("Gabor Signals");
            host.transform.SetParent(parent, false);
            var signals = host.AddComponent<GaborSignals>();
            signals.Build();
            return signals;
        }

        public void Play(GaborCue cue, GaborHand hand)
        {
            if (cue == GaborCue.None)
            {
                return;
            }

            AudioSource source = _sources[(int)cue];
            if (source != null)
            {
                source.Play();
            }

            if (cue == GaborCue.Wrong)
            {
                Tap(hand);
            }
        }

        private void Build()
        {
            try
            {
                // The low tone needs more to sound as loud as the others.
                Add(GaborCue.FirstFlash, GaborTone.Create(520f, 0.070f, 0.22f));
                Add(GaborCue.SecondFlash, GaborTone.Create(660f, 0.070f, 0.20f));
                Add(GaborCue.Correct, GaborTone.Create(880f, 0.055f, 0.17f));
                Add(GaborCue.Wrong, GaborTone.Create(240f, 0.090f, 0.34f));
            }
            catch (Exception exception)
            {
                // The flashes can be told apart without them.
                Debug.LogWarning("[GaborSignals] The tones are off: " + exception.Message);
            }
        }

        private void Add(GaborCue cue, float[] samples)
        {
            AudioClip clip = AudioClip.Create("Gabor " + cue, samples.Length, 1, GaborTone.SampleRate, false);
            clip.SetData(samples, 0);
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.priority = 0;
            source.clip = clip;
            _sources[(int)cue] = source;
        }

        private void Tap(GaborHand hand)
        {
            if (_hasFailed || !UIHaptics.IsEnabled)
            {
                return;
            }

            try
            {
                InputDevice device = InputDevices.GetDeviceAtXRNode(hand == GaborHand.Left ? XRNode.LeftHand : XRNode.RightHand);
                if (device.isValid)
                {
                    device.SendHapticImpulse(0u, TapAmplitude, TapSeconds);
                }
            }
            catch (Exception exception)
            {
                _hasFailed = true;
                Debug.LogWarning("[GaborSignals] The taps are off: " + exception.Message);
            }
        }

        private void OnDestroy()
        {
            foreach (AudioSource source in _sources)
            {
                if (source != null)
                {
                    Destroy(source.clip);
                }
            }
        }
    }

    // A short sine that rises and falls along a cosine. It begins and ends at zero, so there is no click.
    internal static class GaborTone
    {
        public const int SampleRate = 48000;

        // Shorter slopes can be heard as a tick.
        private const float SlopeSeconds = 0.015f;

        public static float[] Create(float frequency, float seconds, float amplitude)
        {
            int count = Mathf.RoundToInt(seconds * SampleRate) + 1;
            int slope = Mathf.RoundToInt(SlopeSeconds * SampleRate);
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                int toEdge = Mathf.Min(i, count - 1 - i);
                float envelope = toEdge < slope ? 0.5f - 0.5f * Mathf.Cos(Mathf.PI * toEdge / slope) : 1f;
                samples[i] = amplitude * envelope * Mathf.Sin(2f * Mathf.PI * frequency * i / SampleRate);
            }

            return samples;
        }
    }
}
