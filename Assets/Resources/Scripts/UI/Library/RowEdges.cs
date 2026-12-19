using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Positions of a list at which a whole row stands at the upper edge. The kit moves in pixels, and its content ends with the
    /// last row, so that the last page would start in the middle of a row.
    /// </summary>
    internal sealed class RowEdges
    {
        private readonly VirtualScrollList _list;
        private readonly UIScroller _scroller;
        private readonly int _columns;
        private readonly float _pitch;
        private readonly float _gap;

        public RowEdges(VirtualScrollList list, int columns, float pitch, float gap)
        {
            _list = list;
            _scroller = list.GetComponent<UIScroller>();
            _columns = columns;
            _pitch = pitch;
            _gap = gap;
        }

        // Rows that are completely visible below a row edge.
        private int WholeRows => Mathf.Max(1, Mathf.FloorToInt((_scroller.ViewHeight + _gap) / _pitch + 0.001f));

        public float TopOf(int index)
        {
            return index / _columns * _pitch;
        }

        /// <summary>Call after every change of the item count or of the height.</summary>
        public void LeaveRoomBelow()
        {
            float view = _scroller.ViewHeight;
            float height = (_list.ItemCount + _columns - 1) / _columns * _pitch - _gap;
            if (height > view)
            {
                height = view + Mathf.Ceil((height - view) / _pitch - 0.001f) * _pitch;
            }

            _scroller.SetContentHeight(height);
        }

        /// <summary>Shows an item completely and as near to the middle as possible.</summary>
        /// <param name="header">An item above it that should be visible as well, if there is room for both. -1 for none.</param>
        public void Show(int index, int header = -1)
        {
            int row = index / _columns;
            int top = row - WholeRows / 2;
            int first = header / _columns;
            if (header >= 0 && first < top && row - first < WholeRows)
            {
                top = first;
            }

            _list.ScrollToOffset(top * _pitch);
        }

        /// <summary>Moves to the nearest row edge, and further if this item would not be completely visible there.</summary>
        /// <param name="index">-1 for no item.</param>
        public void Settle(int index)
        {
            int top = Mathf.RoundToInt(_list.ScrollOffset / _pitch);
            if (index >= 0)
            {
                int row = index / _columns;
                top = Mathf.Clamp(top, row - WholeRows + 1, row);
            }

            _list.ScrollToOffset(top * _pitch);
        }
    }
}
