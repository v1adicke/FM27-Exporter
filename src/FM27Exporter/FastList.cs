using System;
using System.Collections.Generic;
using FM27Exporter.Core;
using SI.Bindable;
using SI.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27Exporter
{
    internal sealed class FastList : IIndexedList
    {
        private readonly TableView _view;
        private readonly VirtualisedList _list;
        private readonly bool _savedEnabled;
        private readonly float _savedPercent;
        private readonly Boost? _boost;
        private readonly Dictionary<IntPtr, List<VisualElement>> _cells = new Dictionary<IntPtr, List<VisualElement>>();
        private readonly System.Diagnostics.Stopwatch _scrolling = new System.Diagnostics.Stopwatch();
        private int _lastReveal = -1;
        private bool _changed, _restored;

        private FastList(TableView view, VirtualisedList list, Boost? boost)
        {
            _view = view;
            _list = list;
            _savedEnabled = list.OverprovisionEnabled;
            _savedPercent = list.OverprovisionPercent;
            _boost = boost;
        }

        public static FastList? TryCreate(TableView view, int rowsPerStep, out string note)
        {
            try
            {
                var list = view.Table.TryCast<StreamedListView>()?.ListElement;
                var controller = list?.Controller;
                if (list == null || controller == null)
                {
                    note = "no virtualised list";
                    return null;
                }
                var size = controller.ElementSize;
                var viewport = list.ViewportSize;
                if (!(size > 1f) || !(viewport > 1f))
                {
                    note = $"no row size (row {size}, viewport {viewport})";
                    return null;
                }
                var current = list.OverprovisionEnabled ? list.OverprovisionPercent : 0f;
                var target = Math.Max(0f, (rowsPerStep * size / viewport - 1f) / 2f);
                var boost = rowsPerStep > 0 && target > current ? new Boost(current, target) : null;
                note = $"row {size:0.#}px, viewport {viewport:0}px, {list.GetActiveCount()} rows ready" +
                       (boost != null ? $", up to about {rowsPerStep} rows per step" : string.Empty);
                return new FastList(view, list, boost);
            }
            catch (Exception ex)
            {
                note = ex.Message;
                return null;
            }
        }

        public string? Frame(double ms)
        {
            var message = _boost?.Frame(ms);
            if (message != null)
                Apply();
            return message;
        }

        public IReadOnlyList<IIndexedRow> ActiveRows()
        {
            var count = _list.GetActiveCount();
            var rows = new List<IIndexedRow>(count);
            for (var i = 0; i < count; i++)
            {
                var item = _list.GetActiveItem(i);
                var content = item?.Content;
                if (item == null || content == null || item.Index < 0 || Ui.IsHidden(content))
                    continue;
                rows.Add(new Row(item.Index, item.Pointer.ToInt64(), content, _cells));
            }
            return rows;
        }

        public void Reveal(int index)
        {
            var controller = _list.Controller;
            if (index == _lastReveal || controller == null)
            {
                _list.ScrollTo(index);
                return;
            }
            _lastReveal = index;
            if (_boost != null)
            {
                _boost.BeforeStep();
                Apply();
            }
            var size = controller.ElementSize;
            var extra = _list.OverprovisionEnabled ? _list.OverprovisionPercent * _list.ViewportSize / size : 0f;
            var y = controller.GetPosition(index) + Math.Max(0f, extra - 1f) * size;
            var max = Math.Max(0f, _list.ContentSize - _list.ViewportSize);
            var offset = _view.Rows.scrollOffset;
            _scrolling.Start();
            try { _view.Rows.scrollOffset = new Vector2(offset.x, Math.Max(0f, Math.Min(max, y))); }
            finally { _scrolling.Stop(); }
        }

        private void Apply()
        {
            if (_boost == null)
                return;
            if (_boost.Active)
            {
                _list.OverprovisionEnabled = true;
                _list.OverprovisionPercent = _boost.Percent;
                _changed = true;
            }
            else if (_changed)
            {
                _list.OverprovisionPercent = _savedPercent;
                _list.OverprovisionEnabled = _savedEnabled;
            }
        }

        public void Restore()
        {
            if (_restored || !_changed)
                return;
            _restored = true;
            try
            {
                _list.OverprovisionPercent = _savedPercent;
                _list.OverprovisionEnabled = _savedEnabled;
                if (_view.Table.panel != null)
                    _list.UpdateView();
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"Could not restore the list settings: {ex.Message}");
            }
        }

        public double ScrollSeconds => _scrolling.Elapsed.TotalSeconds;

        public string Summary => _boost == null ? "no extra rows"
            : _boost.Disabled ? "extra rows switched off after a long frame"
            : $"extra rows {_savedPercent:0.##} → {_boost.Percent:0.##}";

        private sealed class Row : IIndexedRow
        {
            private readonly VisualElement _content;
            private readonly Dictionary<IntPtr, List<VisualElement>> _cache;
            private List<VisualElement>? _cells;
            private string?[]? _texts;

            public Row(int index, long element, VisualElement content, Dictionary<IntPtr, List<VisualElement>> cache)
            {
                Index = index;
                Element = element;
                _content = content;
                _cache = cache;
            }

            public int Index { get; }
            public long Element { get; }

            private List<VisualElement> Cells
            {
                get
                {
                    if (_cells != null)
                        return _cells;
                    if (!_cache.TryGetValue(_content.Pointer, out _cells) || _cells.Count == 0)
                        _cache[_content.Pointer] = _cells = Ui.FindAll(_content, e => Ui.Classes(e).Contains(TableView.CellClass));
                    return _cells;
                }
            }

            public int CellCount => Cells.Count;

            public string Cell(int index)
            {
                _texts ??= new string?[Cells.Count];
                return _texts[index] ??= TableView.ReadCell(Cells[index]);
            }

            public bool Selected
            {
                get
                {
                    var e = _content;
                    for (var depth = 0; e != null && depth < 3; depth++, e = e.parent)
                        if (e.ClassListContains(TableView.VisibleRow.SelectedClass))
                            return true;
                    return false;
                }
            }
        }
    }
}
