using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Unity.VRTemplate
{
    /// <summary>
    /// Connects a UI slider control to a video player, allowing users to scrub to a particular time in the video.
    /// Does nothing while it is disabled, also when a button or event trigger still calls it.
    /// </summary>
    [RequireComponent(typeof(VideoPlayer))]
    public class VideoTimeScrubControl : MonoBehaviour
    {
        const float k_JumpTimeout = 2f;

        [SerializeField]
        [Tooltip("Video play/pause button GameObject")]
        GameObject m_ButtonPlayOrPause;

        [SerializeField]
        [Tooltip("Slider that controls the video")]
        Slider m_Slider;

        [SerializeField]
        [Tooltip("Play icon sprite")]
        Sprite m_IconPlay;

        [SerializeField]
        [Tooltip("Pause icon sprite")]
        Sprite m_IconPause;

        [SerializeField]
        [Tooltip("Play or pause button image.")]
        Image m_ButtonPlayOrPauseIcon;

        [SerializeField]
        [Tooltip("Text that displays the current time of the video.")]
        TextMeshProUGUI m_VideoTimeText;

        [SerializeField]
        [Tooltip("If checked, the slider will fade off after a few seconds. If unchecked, the slider will remain on.")]
        bool m_HideSliderAfterFewSeconds;

        readonly char[] m_TimeText = new char[32];
        VideoPlayer m_VideoPlayer;
        bool m_IsDragging;
        bool m_IsJumping;
        double m_JumpTarget;
        float m_JumpDeadline;
        int m_ShownTime = -1;
        int m_ShownLength = -1;

        void Awake()
        {
            m_VideoPlayer = GetComponent<VideoPlayer>();
        }

        void Start()
        {
            SetPlayButtonVisible(false);
        }

        void OnEnable()
        {
            m_IsDragging = false;
            m_IsJumping = false;
            m_ShownTime = -1;
            if (m_Slider != null)
            {
                m_Slider.gameObject.SetActive(true);
                if (m_HideSliderAfterFewSeconds)
                {
                    StartCoroutine(HideSliderAfterSeconds());
                }
            }
        }

        void OnDisable()
        {
            StopAllCoroutines();
        }

        void Update()
        {
            UpdateIcon(m_VideoPlayer.isPlaying);

            double length = m_VideoPlayer.length;
            double time = m_IsDragging && m_Slider != null ? m_Slider.value * length : m_VideoPlayer.time;
            if (m_IsJumping)
            {
                // The video player reports the old time until it shows the new picture.
                m_IsJumping = System.Math.Abs(time - m_JumpTarget) > 1.0 && Time.unscaledTime < m_JumpDeadline;
                time = m_IsJumping ? m_JumpTarget : time;
            }

            if (!m_IsDragging && m_Slider != null && m_Slider.isActiveAndEnabled)
            {
                m_Slider.SetValueWithoutNotify(length > 0.0 ? (float)(time / length) : 0f);
            }

            UpdateTimeText((int)time, (int)length);
        }

        public void OnPointerDown()
        {
            if (isActiveAndEnabled)
            {
                VideoStop();
                VideoJump();
            }
        }

        public void OnRelease()
        {
            if (isActiveAndEnabled)
            {
                m_IsDragging = false;
                VideoPlay();
                VideoJump();
            }
        }

        public void OnDrag()
        {
            m_IsDragging = isActiveAndEnabled;
        }

        public void PlayOrPauseVideo()
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            if (m_VideoPlayer.isPlaying)
            {
                VideoStop();
            }
            else
            {
                VideoPlay();
            }
        }

        IEnumerator HideSliderAfterSeconds(float duration = 1f)
        {
            yield return new WaitForSeconds(duration);
            m_Slider.gameObject.SetActive(false);
        }

        void VideoJump()
        {
            if (m_Slider == null || m_VideoPlayer.length <= 0.0)
            {
                return;
            }

            m_JumpTarget = m_Slider.value * m_VideoPlayer.length;
            m_JumpDeadline = Time.unscaledTime + k_JumpTimeout;
            m_IsJumping = true;
            m_VideoPlayer.time = m_JumpTarget;
        }

        void VideoStop()
        {
            m_VideoPlayer.Pause();
            SetPlayButtonVisible(true);
        }

        void VideoPlay()
        {
            m_VideoPlayer.Play();
            SetPlayButtonVisible(false);
        }

        void SetPlayButtonVisible(bool isVisible)
        {
            if (m_ButtonPlayOrPause != null)
            {
                m_ButtonPlayOrPause.SetActive(isVisible);
            }
        }

        void UpdateIcon(bool isPlaying)
        {
            if (m_ButtonPlayOrPauseIcon != null)
            {
                m_ButtonPlayOrPauseIcon.sprite = isPlaying ? m_IconPause : m_IconPlay;
            }
        }

        // Runs every frame: touches the text only when another second is shown, and creates no strings.
        void UpdateTimeText(int time, int length)
        {
            if (m_VideoTimeText == null || !m_VideoTimeText.isActiveAndEnabled || (time == m_ShownTime && length == m_ShownLength))
            {
                return;
            }

            m_ShownTime = time;
            m_ShownLength = length;
            bool withHours = length >= 3600 || time >= 3600;
            int end = AppendTime(0, time, withHours);
            m_TimeText[end++] = ' ';
            m_TimeText[end++] = '/';
            m_TimeText[end++] = ' ';
            end = AppendTime(end, length, withHours);
            m_VideoTimeText.SetCharArray(m_TimeText, 0, end);
        }

        int AppendTime(int end, int seconds, bool withHours)
        {
            seconds = Mathf.Clamp(seconds, 0, 100 * 3600 - 1);
            if (withHours)
            {
                end = AppendTwoDigits(end, seconds / 3600);
                m_TimeText[end++] = ':';
            }

            end = AppendTwoDigits(end, seconds / 60 % 60);
            m_TimeText[end++] = ':';
            return AppendTwoDigits(end, seconds % 60);
        }

        int AppendTwoDigits(int end, int value)
        {
            m_TimeText[end++] = (char)('0' + value / 10);
            m_TimeText[end++] = (char)('0' + value % 10);
            return end;
        }
    }
}
