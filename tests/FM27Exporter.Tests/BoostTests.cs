using FM27Exporter.Core;
using Xunit;

namespace FM27Exporter.Tests
{
    public class BoostTests
    {
        [Fact]
        public void StartsAtTheGameSettingAndGrowsStepByStep()
        {
            var boost = new Boost(0.5f, 3f);
            Assert.Equal(0.5f, boost.Percent);
            Assert.False(boost.Active);
            boost.BeforeStep();
            Assert.Equal(1f, boost.Percent);
            boost.BeforeStep();
            Assert.Equal(1.5f, boost.Percent);
            boost.BeforeStep();
            Assert.Equal(2.25f, boost.Percent);
            boost.BeforeStep();
            Assert.Equal(3f, boost.Percent);
            boost.BeforeStep();
            Assert.Equal(3f, boost.Percent);
        }

        [Fact]
        public void SlowFrameHalvesAndCapsGrowth()
        {
            var boost = new Boost(0.5f, 8f);
            for (var i = 0; i < 4; i++)
                boost.BeforeStep();
            var before = boost.Percent;
            Assert.NotNull(boost.Frame(400));
            Assert.Equal(before / 2f, boost.Percent);
            Assert.Null(boost.Frame(400));
            for (var i = 0; i < 5; i++)
                boost.BeforeStep();
            Assert.Equal(before / 2f, boost.Percent);
        }

        [Fact]
        public void LongFrameSwitchesOff()
        {
            var boost = new Boost(0.5f, 8f);
            boost.BeforeStep();
            boost.BeforeStep();
            Assert.NotNull(boost.Frame(2000));
            Assert.True(boost.Disabled);
            Assert.False(boost.Active);
            Assert.Equal(0.5f, boost.Percent);
            boost.BeforeStep();
            Assert.Equal(0.5f, boost.Percent);
        }

        [Fact]
        public void FastFramesChangeNothing()
        {
            var boost = new Boost(0.5f, 2f);
            boost.BeforeStep();
            Assert.Null(boost.Frame(40));
            Assert.Equal(1f, boost.Percent);
        }

        [Fact]
        public void SlowFramesWithoutExtraRowsAreIgnored()
        {
            var boost = new Boost(0.5f, 2f);
            Assert.Null(boost.Frame(5000));
            Assert.False(boost.Disabled);
        }
    }
}
