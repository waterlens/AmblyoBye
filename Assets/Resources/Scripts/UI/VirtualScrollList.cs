using System;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>One pooled cell. Bind is called whenever the cell shows another item.</summary>
    public abstract class VirtualRow : MonoBehaviour
    {
        public int Index { get; internal set; } = -1;

        /// <summary>Must not allocate, because it runs while scrolling: assign texts that exist already.</summary>
        public abstract void Bind(int index);
    }

    /// <summary>
    /// List or grid with a fixed number of cells, whatever the number of items. Item i always sits at the same place of the
    /// content, and scrolling binds only cells that enter the view.
    /// </summary>
    public sealed class VirtualScrollList : MonoBehaviour
    {
        private const float RowsPerSecond = 15f;
        private const float SlowestStick = 900f;

        private UIScroller _scroller;
        private Func<RectTransform, VirtualRow> _createCell;
        private VirtualRow[] _cells = Array.Empty<VirtualRow>();
        private float _rowPitch;
        private float _cellPitchX;
        private Vector2 _cellSize;
        private int _columns;
        private int _poolRows;

        /// <summary>Raised when <see cref="FirstVisibleIndex"/> or <see cref="LastVisibleIndex"/> changes.</summary>
        public event Action VisibleRangeChanged;

        public int ItemCount { get; private set; }

        /// <summary>Number of cells: (visible rows + 2) x columns.</summary>
        public int PooledRowCount => _cells.Length;

        /// <summary>-1 while the list is empty.</summary>
        public int FirstVisibleIndex { get; private set; } = -1;

        /// <summary>-1 while the list is empty.</summary>
        public int LastVisibleIndex { get; private set; } = -1;

        /// <summary>Usable width left of the scrollbar.</summary>
        public float ContentWidth => _scroller.ContentWidth;

        public float ScrollOffset => _scroller.Offset;

        /// <summary>The cell that shows an item, or null when it is not pooled at the moment.</summary>
        public VirtualRow GetBoundRow(int index)
        {
            if (index < 0 || index >= ItemCount)
            {
                return null;
            }

            VirtualRow cell = _cells[index % _cells.Length];
            return cell != null && cell.Index == index ? cell : null;
        }

        /// <summary>List with one column. Rows are rowHeight high and as wide as the view minus the 52 px scrollbar lane.</summary>
        public static VirtualScrollList Create(Transform parent, string name, Rect rectPx, float rowHeight,
            Func<RectTransform, VirtualRow> createRow)
        {
            return Build(parent, name, rectPx, 1, new Vector2(rectPx.width - UIScroller.LaneWidth, rowHeight), Vector2.zero, createRow);
        }

        /// <summary>Grid, or a list with gaps when columns is 1. A column count and cell width that do not fit are not corrected.</summary>
        public static VirtualScrollList CreateGrid(Transform parent, string name, Rect rectPx, int columns, Vector2 cellSize, Vector2 spacing,
            Func<RectTransform, VirtualRow> createCell)
        {
            return Build(parent, name, rectPx, Mathf.Max(1, columns), cellSize, spacing, createCell);
        }

        /// <summary>Call when the data changed. Binds all visible cells again.</summary>
        /// <param name="keepPosition">False scrolls to the top.</param>
        public void SetItemCount(int count, bool keepPosition)
        {
            ItemCount = Mathf.Max(0, count);
            Invalidate();
            if (!keepPosition)
            {
                _scroller.JumpTo(0f);
            }

            // Clamps the position and ends inertia that would leave a shorter list.
            _scroller.SetContentHeight(ContentHeight(ItemCount));
            UpdateCells();
        }

        /// <summary>Binds all visible cells again without moving.</summary>
        public void RefreshVisible()
        {
            Invalidate();
            UpdateCells();
        }

        /// <summary>Binds one item again when it is pooled. Cheaper than RefreshVisible.</summary>
        public void RefreshItem(int index)
        {
            VirtualRow cell = GetBoundRow(index);
            if (cell != null)
            {
                BindCell(cell, index);
            }
        }

        /// <summary>Jumps to a position in pixels from the top, limited to the content. Ends inertia and glides.</summary>
        public void ScrollToOffset(float offset)
        {
            _scroller.JumpTo(offset);
        }

        public void ScrollToIndex(int index, bool center = false, bool animated = false)
        {
            if (ItemCount == 0)
            {
                return;
            }

            float top = Mathf.Clamp(index, 0, ItemCount - 1) / _columns * _rowPitch;
            float view = _scroller.ViewHeight;
            float offset = _scroller.Offset;
            if (center)
            {
                offset = top - (view - _cellSize.y) * 0.5f;
            }
            else if (top < offset)
            {
                offset = top;
            }
            else if (top + _cellSize.y > offset + view)
            {
                offset = top + _cellSize.y - view;
            }

            if (animated && isActiveAndEnabled)
            {
                _scroller.GlideTo(offset);
            }
            else
            {
                _scroller.JumpTo(offset);
            }
        }

        private static VirtualScrollList Build(Transform parent, string name, Rect rectPx, int columns, Vector2 cellSize, Vector2 spacing,
            Func<RectTransform, VirtualRow> createCell)
        {
            RectTransform rect = UIBuilder.CreateRect(parent, name, rectPx.x, rectPx.y, rectPx.width, rectPx.height);
            UIScroller scroller = UIScroller.Create(rect);
            var list = rect.gameObject.AddComponent<VirtualScrollList>();
            list._scroller = scroller;
            list._createCell = createCell;
            list._columns = columns;
            list._cellSize = cellSize;
            list._rowPitch = Mathf.Max(cellSize.y + spacing.y, 1f);
            list._cellPitchX = cellSize.x + spacing.x;
            scroller.StickSpeed = Mathf.Max(RowsPerSecond * list._rowPitch / columns, SlowestStick);
            list.GrowPool();
            scroller.Moved += list.UpdateCells;
            scroller.Resized += list.OnResized;
            return list;
        }

        /// <summary>Creates the cells for the current height. A list that shrinks keeps its cells.</summary>
        private bool GrowPool()
        {
            int rows = Mathf.CeilToInt(_scroller.ViewHeight / _rowPitch) + 2;
            if (rows <= _poolRows)
            {
                return false;
            }

            int old = _cells.Length;
            _poolRows = rows;
            Array.Resize(ref _cells, rows * _columns);
            for (int i = old; i < _cells.Length; i++)
            {
                RectTransform cell = UIBuilder.CreateRect(_scroller.Content, name + "Cell" + i, 0f, 0f, _cellSize.x, _cellSize.y);
                _cells[i] = _createCell(cell);
                cell.gameObject.SetActive(false);
            }

            return true;
        }

        private void OnResized()
        {
            if (GrowPool())
            {
                // Every item has another cell now.
                Invalidate();
            }

            UpdateCells();
        }

        private float ContentHeight(int count)
        {
            int rows = (count + _columns - 1) / _columns;
            return rows == 0 ? 0f : rows * _rowPitch - (_rowPitch - _cellSize.y);
        }

        private void Invalidate()
        {
            for (int i = 0; i < _cells.Length; i++)
            {
                if (_cells[i] != null)
                {
                    _cells[i].Index = -1;
                }
            }
        }

        private void UpdateCells()
        {
            int rows = (ItemCount + _columns - 1) / _columns;
            int topRow = Mathf.Clamp(Mathf.FloorToInt(_scroller.Offset / _rowPitch), 0, Mathf.Max(0, rows - 1));

            // The pool never reaches beyond the last row, so cells are hidden only when the list is shorter than the pool.
            int firstRow = Mathf.Clamp(topRow, 0, Mathf.Max(0, rows - _poolRows));
            int first = firstRow * _columns;
            for (int i = 0; i < _cells.Length; i++)
            {
                int index = first + i;
                VirtualRow cell = _cells[index % _cells.Length];
                if (cell == null)
                {
                    continue;
                }

                bool isUsed = index < ItemCount;
                if (cell.gameObject.activeSelf != isUsed)
                {
                    cell.gameObject.SetActive(isUsed);
                }

                if (!isUsed || cell.Index == index)
                {
                    continue;
                }

                cell.Index = index;
                var rect = (RectTransform)cell.transform;
                UIBuilder.Place(rect, index % _columns * _cellPitchX, index / _columns * _rowPitch, rect.sizeDelta.x, rect.sizeDelta.y);
                BindCell(cell, index);
            }

            UpdateVisibleRange(topRow, rows);
        }

        private static void BindCell(VirtualRow cell, int index)
        {
            try
            {
                cell.Bind(index);
            }
            catch (Exception exception)
            {
                // One item with unexpected data must not leave the rest of the list empty.
                Debug.LogException(exception, cell);
            }
        }

        private void UpdateVisibleRange(int topRow, int rows)
        {
            int first = -1;
            int last = -1;
            if (rows > 0)
            {
                int bottomRow = Mathf.Min(rows - 1, Mathf.CeilToInt((_scroller.Offset + _scroller.ViewHeight) / _rowPitch) - 1);
                first = topRow * _columns;
                last = Mathf.Min(ItemCount - 1, Mathf.Max(bottomRow, topRow) * _columns + _columns - 1);
            }

            if (first != FirstVisibleIndex || last != LastVisibleIndex)
            {
                FirstVisibleIndex = first;
                LastVisibleIndex = last;
                VisibleRangeChanged?.Invoke();
            }
        }
    }
}
