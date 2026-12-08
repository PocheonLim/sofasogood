using NUnit.Framework;
using SofaSoGood.Unity.View;
using UnityEngine;

namespace SofaSoGood.Tests
{
    public class IsoMapperTests
    {
        [Test]
        public void GridToWorld_MatchesSpecFormula()
        {
            Assert.AreEqual(Vector2.zero, IsoMapper.GridToWorld(0, 0));
            Assert.AreEqual(new Vector2(0.5f, -0.25f), IsoMapper.GridToWorld(1, 0));
            Assert.AreEqual(new Vector2(-0.5f, -0.25f), IsoMapper.GridToWorld(0, 1));
            Assert.AreEqual(new Vector2(1.5f, -2.75f), IsoMapper.GridToWorld(7, 4));
        }

        [Test]
        public void WorldToGrid_RoundTrips()
        {
            for (int x = -2; x < 12; x++)
                for (int y = -2; y < 9; y++)
                    Assert.AreEqual(new Vector2Int(x, y), IsoMapper.WorldToGrid(IsoMapper.GridToWorld(x, y)));
        }

        [Test]
        public void WorldToGrid_RoundsClickNearTileCenter()
        {
            var w = IsoMapper.GridToWorld(3, 2) + new Vector2(0.1f, 0.05f);
            Assert.AreEqual(new Vector2Int(3, 2), IsoMapper.WorldToGrid(w));
        }

        [Test]
        public void GridBounds_CoversAllTileCorners()
        {
            var b = IsoMapper.GridBounds(10, 7);
            Assert.AreEqual(0.25f, b.yMax, 1e-5);           // (0,0) 타일 윗꼭짓점
            Assert.AreEqual(5.0f, b.xMax, 1e-5);            // (9,0) 타일 오른꼭짓점
            Assert.AreEqual(-3.5f, b.xMin, 1e-5);           // (0,6) 타일 왼꼭짓점
            Assert.AreEqual(-4.0f, b.yMin, 1e-5);           // (9,6) 타일 아랫꼭짓점: -(9.5 + 6.5) * 0.25
        }
    }

    public class CameraScaleTests
    {
        [TestCase(720, 0, 2)]
        [TestCase(1080, 0, 3)]
        [TestCase(1440, 0, 4)]
        [TestCase(1600, 0, 4)]
        [TestCase(2160, 0, 6)]
        [TestCase(1080, 1, 2)]
        [TestCase(720, 1, 1)]
        [TestCase(360, 1, 1)]
        [TestCase(200, 0, 1)]
        public void ScaleFor_IsIntegerAndMatchesSpecTable(int h, int zoom, int expected)
        {
            Assert.AreEqual(expected, CameraController.ScaleFor(h, zoom));
        }

        [TestCase(1080, 2f)]
        [TestCase(720, 1f)]
        [TestCase(1440, 3f)]
        [TestCase(2160, 4f)]
        public void UiScale_IsRoundOfHeightOver540(int h, float expected)
        {
            Assert.AreEqual(expected, SofaSoGood.Unity.UI.UIRoot.ScaleFor(h));
        }
    }
}
