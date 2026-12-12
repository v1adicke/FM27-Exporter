using System;
using System.Collections.Generic;

namespace FM27Exporter.Core
{
    public enum PaneDirection
    {
        Unknown,
        LeftToRight,
        RightToLeft,
        Mixed,
    }

    public readonly struct ColumnAlignment
    {
        public ColumnAlignment(int compared, float minOffset, float maxOffset)
        {
            Compared = compared;
            MinOffset = minOffset;
            MaxOffset = maxOffset;
        }

        public int Compared { get; }
        public float MinOffset { get; }
        public float MaxOffset { get; }
        public float Spread => Compared == 0 ? 0f : MaxOffset - MinOffset;
    }

    // Game 27.2.0 stores the header panes of a table in reverse (StreamedTable.CreateColumn inserts each one in
    // front) and lays them out with the class "row-direction-inverted"; the cells of a row stay in column order.
    // Earlier versions store both in column order. So the tree order of the panes says nothing by itself: the panes
    // are reversed when they run across the screen the other way than the cells of a row do. Comparing the two
    // directions, not one of them with "left to right", keeps this true in right-to-left languages.
    public static class ColumnOrder
    {
        public const float Tolerance = 0.5f;

        public static PaneDirection Direction(IReadOnlyList<float?> left)
        {
            bool rising = false, falling = false;
            float? previous = null;
            for (var i = 0; i < left.Count; i++)
            {
                if (!Known(left[i]))
                    continue;
                if (previous.HasValue)
                {
                    var step = left[i]!.Value - previous.Value;
                    if (step > Tolerance)
                        rising = true;
                    else if (step < -Tolerance)
                        falling = true;
                }
                previous = left[i];
            }
            if (rising && falling)
                return PaneDirection.Mixed;
            return rising ? PaneDirection.LeftToRight : falling ? PaneDirection.RightToLeft : PaneDirection.Unknown;
        }

        public static bool? Reversed(PaneDirection panes, PaneDirection cells)
        {
            if (!Single(panes) || !Single(cells))
                return null;
            return panes != cells;
        }

        public static int[] Order(int count, bool reversed)
        {
            var order = new int[count];
            for (var i = 0; i < count; i++)
                order[i] = reversed ? count - 1 - i : i;
            return order;
        }

        public static ColumnAlignment Alignment(IReadOnlyList<float?> headerLeft, IReadOnlyList<float?> cellLeft)
        {
            var compared = 0;
            float min = 0f, max = 0f;
            var count = Math.Min(headerLeft.Count, cellLeft.Count);
            for (var c = 0; c < count; c++)
            {
                if (!Known(headerLeft[c]) || !Known(cellLeft[c]))
                    continue;
                var offset = headerLeft[c]!.Value - cellLeft[c]!.Value;
                if (compared == 0 || offset < min)
                    min = offset;
                if (compared == 0 || offset > max)
                    max = offset;
                compared++;
            }
            return new ColumnAlignment(compared, min, max);
        }

        private static bool Single(PaneDirection direction) =>
            direction == PaneDirection.LeftToRight || direction == PaneDirection.RightToLeft;

        private static bool Known(float? value) =>
            value.HasValue && !float.IsNaN(value.Value) && !float.IsInfinity(value.Value);
    }
}
