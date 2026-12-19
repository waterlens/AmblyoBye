using AmblyoBye.Media;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>A drawn placeholder, and above it a real frame of the movie as soon as there is one.</summary>
    internal sealed class MovieCover
    {
        private static readonly Color Hidden = new Color(1f, 1f, 1f, 0f);

        private readonly VideoThumbnailService _covers;
        private readonly UIRoundedImage _placeholder;
        private readonly UIRoundedImage _picture;
        private MovieEntry _movie;

        public MovieCover(Transform parent, string name, float x, float y, float width, float height, float radius, VideoThumbnailService covers)
        {
            _covers = covers;
            _placeholder = UIBuilder.CreateImage(parent, name + "Placeholder", x, y, width, height, null, radius);
            _picture = UIBuilder.CreateImage(parent, name, x, y, width, height, null, radius);
            _picture.enabled = false;
        }

        /// <summary>Shows another movie at once. The old picture never stays on the new card.</summary>
        public void Show(MovieEntry movie, int seed)
        {
            _movie = movie;
            Clear();
            _placeholder.Texture = UIAssets.GetPlaceholderCover(seed);
            Refresh(false);
        }

        /// <summary>
        /// Shows what the service has at the moment; false means nothing yet. Visible covers need this in every frame: the
        /// textures belong to the service, which destroys those that nobody asks for.
        /// </summary>
        public bool Refresh(bool animated)
        {
            if (_movie == null || _covers == null || !_covers.TryGet(_movie, out Texture2D texture) || texture == null)
            {
                Clear();
                return false;
            }

            if (_picture.enabled && ReferenceEquals(_picture.Texture, texture))
            {
                if (_placeholder.enabled && _picture.color.a >= 1f)
                {
                    _placeholder.enabled = false;
                }

                return true;
            }

            bool fades = animated && !_picture.enabled;
            UIAnimator.Stop(_picture);
            _picture.Texture = texture;
            _picture.color = fades ? Hidden : Color.white;
            _picture.enabled = true;
            if (fades)
            {
                UIAnimator.Tint(_picture, Color.white);
            }

            return true;
        }

        private void Clear()
        {
            if (_picture.enabled)
            {
                UIAnimator.Stop(_picture);
                _picture.enabled = false;
                _picture.Texture = null;
            }

            if (!_placeholder.enabled)
            {
                _placeholder.enabled = true;
            }
        }
    }
}
