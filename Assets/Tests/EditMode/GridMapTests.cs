using System.Collections.Generic;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Path;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    public class GridMapTests
    {
        DataSet _data;
        GridMap _map;

        [SetUp]
        public void SetUp()
        {
            _data = TestData.Load();
            _map = GridMap.Build(_data.Factory("tier1"));
        }

        [Test]
        public void StationsWarehouseAndPileAreBlocked()
        {
            var f = _data.Factory("tier1");
            foreach (var st in f.Stations)
                for (int x = 0; x < st.Footprint.X; x++)
                    Assert.IsFalse(_map.IsWalkable(st.Pos.X + x, st.Pos.Y), st.Id);
            Assert.IsFalse(_map.IsWalkable(7, 5));
            Assert.IsFalse(_map.IsWalkable(8, 5));
            Assert.IsFalse(_map.IsWalkable(0, 3));
            // 10x7 = 70칸 - 스테이션 6칸 - 창고 2칸 - 자재 1칸
            Assert.AreEqual(61, _map.WalkableCount);
        }

        [Test]
        public void AllWorkSpotsAreWalkableAndReachable()
        {
            var f = _data.Factory("tier1");
            var astar = new AStar(_map);
            var path = new List<GridPos>();
            var spots = new List<GridPos>();
            spots.AddRange(f.MaterialIn.WorkSpots);
            spots.AddRange(f.Warehouse.WorkSpots);
            spots.AddRange(f.DockOut.WorkSpots);
            foreach (var st in f.Stations) spots.AddRange(st.WorkSpots);
            foreach (var a in spots)
            {
                Assert.IsTrue(_map.IsWalkable(a), a.ToString());
                foreach (var b in spots) Assert.IsTrue(astar.FindPath(a, b, path), $"{a} → {b}");
            }
        }

        [Test]
        public void PathIsShortest_4Dir_AndAvoidsBlocked()
        {
            var astar = new AStar(_map);
            var path = new List<GridPos>();
            // (2,4) → (2,2): 가공 스테이션 (2,3)을 돌아가야 한다 → 4칸
            Assert.IsTrue(astar.FindPath(new GridPos(2, 4), new GridPos(2, 2), path));
            Assert.AreEqual(4, path.Count);
            var prev = new GridPos(2, 4);
            foreach (var p in path)
            {
                Assert.IsTrue(_map.IsWalkable(p));
                Assert.AreEqual(1, System.Math.Abs(p.X - prev.X) + System.Math.Abs(p.Y - prev.Y));
                prev = p;
            }
            Assert.AreEqual(new GridPos(2, 2), path[path.Count - 1]);
        }

        [Test]
        public void PathIsDeterministic()
        {
            var a = new List<GridPos>();
            var b = new List<GridPos>();
            new AStar(_map).FindPath(new GridPos(1, 3), new GridPos(9, 5), a);
            new AStar(_map).FindPath(new GridPos(1, 3), new GridPos(9, 5), b);
            CollectionAssert.AreEqual(a, b);
        }

        [Test]
        public void BlockedTargetFails()
        {
            Assert.IsFalse(new AStar(_map).FindPath(new GridPos(1, 3), new GridPos(2, 3), new List<GridPos>()));
        }

        [Test]
        public void NewGame_CreatesStationStatesInFactoryOrder()
        {
            var s = Simulation.NewGame(_data, 1);
            Assert.AreEqual(4, s.Stations.Count);
            Assert.AreEqual("st_cut", s.Stations[0].Id);
            Assert.AreEqual("edge", s.Station("st_edge").Process);
            Assert.AreEqual(-1, s.Stations[0].Current);
        }
    }
}
