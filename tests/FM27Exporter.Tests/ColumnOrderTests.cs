using System.Collections.Generic;
using FM27Exporter.Core;
using Xunit;

namespace FM27Exporter.Tests
{
    public class ColumnOrderTests
    {
        private static float?[] Lefts(params float?[] values) => values;

        [Fact]
        public void DirectionFollowsThePositionsInTreeOrder()
        {
            Assert.Equal(PaneDirection.LeftToRight, ColumnOrder.Direction(Lefts(0f, 40f, 240f, 320f)));
            Assert.Equal(PaneDirection.RightToLeft, ColumnOrder.Direction(Lefts(320f, 240f, 40f, 0f)));
            Assert.Equal(PaneDirection.Mixed, ColumnOrder.Direction(Lefts(100f, 0f, 200f)));
        }

        [Fact]
        public void ElementsWithoutAPositionAreSkipped()
        {
            Assert.Equal(PaneDirection.LeftToRight, ColumnOrder.Direction(Lefts(0f, null, 100f)));
            Assert.Equal(PaneDirection.RightToLeft, ColumnOrder.Direction(Lefts(float.NaN, 10f, float.PositiveInfinity, 0f)));
        }

        [Fact]
        public void ElementsAtTheSamePositionDoNotSetADirection()
        {
            Assert.Equal(PaneDirection.LeftToRight, ColumnOrder.Direction(Lefts(0f, 0.2f, 50f)));
            Assert.Equal(PaneDirection.RightToLeft, ColumnOrder.Direction(Lefts(50f, 50.2f, 0f)));
        }

        [Fact]
        public void WithoutTwoDistinctPositionsTheDirectionIsUnknown()
        {
            Assert.Equal(PaneDirection.Unknown, ColumnOrder.Direction(Lefts()));
            Assert.Equal(PaneDirection.Unknown, ColumnOrder.Direction(Lefts(5f)));
            Assert.Equal(PaneDirection.Unknown, ColumnOrder.Direction(Lefts(7f, 7f, 7f)));
            Assert.Equal(PaneDirection.Unknown, ColumnOrder.Direction(Lefts(null, null, null)));
            Assert.Equal(PaneDirection.Unknown, ColumnOrder.Direction(Lefts(null, 5f, null)));
        }

        [Theory]
        // panes, cells, reversed                                                  game    language
        [InlineData(PaneDirection.LeftToRight, PaneDirection.LeftToRight, false)] // ≤ 27.1  left to right
        [InlineData(PaneDirection.RightToLeft, PaneDirection.LeftToRight, true)]  // 27.2    left to right
        [InlineData(PaneDirection.RightToLeft, PaneDirection.RightToLeft, false)] // ≤ 27.1  right to left
        [InlineData(PaneDirection.LeftToRight, PaneDirection.RightToLeft, true)]  // 27.2    right to left
        public void PanesAreReversedWhenTheyRunAgainstTheCells(PaneDirection panes, PaneDirection cells, bool reversed)
        {
            Assert.Equal(reversed, ColumnOrder.Reversed(panes, cells));
        }

        [Theory]
        [InlineData(PaneDirection.Unknown, PaneDirection.LeftToRight)]
        [InlineData(PaneDirection.Mixed, PaneDirection.LeftToRight)]
        [InlineData(PaneDirection.RightToLeft, PaneDirection.Unknown)]
        [InlineData(PaneDirection.RightToLeft, PaneDirection.Mixed)]
        [InlineData(PaneDirection.Unknown, PaneDirection.Unknown)]
        public void WithoutBothDirectionsThePositionsDoNotDecide(PaneDirection panes, PaneDirection cells)
        {
            Assert.Null(ColumnOrder.Reversed(panes, cells));
        }

        [Fact]
        public void OrderListsThePanesColumnByColumn()
        {
            Assert.Equal(new[] { 0, 1, 2, 3 }, ColumnOrder.Order(4, reversed: false));
            Assert.Equal(new[] { 3, 2, 1, 0 }, ColumnOrder.Order(4, reversed: true));
            Assert.Empty(ColumnOrder.Order(0, reversed: true));
        }

        // github.com/v1adicke/fm27-exporter/issues/3: the header panes of game 27.2.0, in the order of the element
        // tree, as written to the reporter's diagnostics file by plugin 1.0.0.
        private static readonly string[] Issue3Panes =
        {
            "Important Matches", "No.", "Wage", "DoB", "Versatility", "Personality", "Professionalism", "Age", "Right Foot",
            "Left Foot", "Due Date", "Home-Grown Status", "CA", "PA", "Tackling", "Technique", "Penalty Taking", "Passing",
            "Marking", "Long Throws", "Long Shots", "Heading", "Free Kick Taking", "First Touch", "Finishing", "Dribbling",
            "Crossing", "Corners", "Strength", "Stamina", "Pace", "Natural Fitness", "Jumping Reach", "Balance", "Agility",
            "Acceleration", "Work Rate", "Vision", "Team Work", "Positioning", "Off The Ball", "Leadership", "Determination",
            "Decisions", "Concentration", "Composure", "Bravery", "Anticipation", "Aggression", "Throwing",
            "Rushing Out (Tendency)", "Reflexes", "Punching", "One On Ones", "Kicking", "Handling", "Eccentricity",
            "Communication", "Command Of Area", "Aerial Reach", "Flair", "Sec. Position", "Position", "Player", "Unique ID", "",
        };

        [Theory]
        [InlineData(0, "")]                   // the tick box
        [InlineData(1, "Unique ID")]          // 2000447273
        [InlineData(2, "Player")]
        [InlineData(3, "Position")]           // GK
        [InlineData(52, "PA")]                // 179
        [InlineData(53, "CA")]                // 163
        [InlineData(56, "Left Foot")]         // Reasonable
        [InlineData(57, "Right Foot")]        // Very Strong
        [InlineData(58, "Age")]               // 22
        [InlineData(62, "DoB")]               // 14/10/2007
        [InlineData(63, "Wage")]              // £70K p/w
        [InlineData(65, "Important Matches")]
        public void Issue3_HeadingsOf27_2AreOverTheirOwnCells(int cell, string heading)
        {
            var count = Issue3Panes.Length;
            var paneLeft = new float?[count];
            var cellLeft = new float?[count];
            for (var i = 0; i < count; i++)
            {
                paneLeft[i] = 40f + 90f * (count - 1 - i); // row-reverse: the first pane in the tree is the last column
                cellLeft[i] = 40f + 90f * i;
            }
            var reversed = ColumnOrder.Reversed(ColumnOrder.Direction(paneLeft), ColumnOrder.Direction(cellLeft));
            Assert.True(reversed);
            var order = ColumnOrder.Order(count, reversed!.Value);
            Assert.Equal(heading, Issue3Panes[order[cell]]);
        }

        [Fact]
        public void AlignedColumnsHaveNoSpread()
        {
            var alignment = ColumnOrder.Alignment(Lefts(12f, 52f, 252f), Lefts(10f, 50f, 250f));
            Assert.Equal(3, alignment.Compared);
            Assert.Equal(2f, alignment.MinOffset);
            Assert.Equal(2f, alignment.MaxOffset);
            Assert.Equal(0f, alignment.Spread);
        }

        [Fact]
        public void HeadingsOverTheWrongCellsShowAsSpread()
        {
            var alignment = ColumnOrder.Alignment(Lefts(250f, 50f, 10f), Lefts(10f, 50f, 250f));
            Assert.Equal(3, alignment.Compared);
            Assert.Equal(480f, alignment.Spread);
        }

        [Fact]
        public void AlignmentSkipsColumnsWithoutAPosition()
        {
            var alignment = ColumnOrder.Alignment(Lefts(10f, null, 250f, 300f), new List<float?> { 10f, 50f, float.NaN });
            Assert.Equal(1, alignment.Compared);
            Assert.Equal(0f, alignment.Spread);
            Assert.Equal(0, ColumnOrder.Alignment(Lefts(), Lefts()).Compared);
            Assert.Equal(0f, ColumnOrder.Alignment(Lefts(), Lefts()).Spread);
        }
    }
}
