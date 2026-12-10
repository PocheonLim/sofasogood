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
        public void OnlyMachinesAreBlocked()
        {
            var f = _data.Factory("tier1");
            foreach (var st in f.Stations)
                for (int x = 0; x < st.Footprint.X; x++)
                    Assert.IsFalse(_map.IsWalkable(st.Pos.X + x, st.Pos.Y), st.Id);
            // 대차 자리·파렛트 자리·내려놓는 자리·출고 칸은 걸을 수 있다
            foreach (var p in f.MaterialIn.StageCells) Assert.IsTrue(_map.IsWalkable(p));
            foreach (var p in f.CartStore) Assert.IsTrue(_map.IsWalkable(p));
            foreach (var p in f.MaterialIn.PalletSpots) Assert.IsTrue(_map.IsWalkable(p));
            foreach (var p in f.Outbound.Cells) Assert.IsTrue(_map.IsWalkable(p));
            foreach (var p in f.Carts) Assert.IsTrue(_map.IsWalkable(p));
            // 14x9 = 126칸 - 가공 1 - 엣지 3 - 조립 2 - 포장 1
            Assert.AreEqual(119, _map.WalkableCount);
        }

        [Test]
        public void AllSpotsAreWalkableAndReachable()
        {
            var f = _data.Factory("tier1");
            var astar = new AStar(_map);
            var path = new List<GridPos>();
            var spots = new List<GridPos>();
            spots.AddRange(f.MaterialIn.WorkSpots);
            spots.AddRange(f.Outbound.WorkSpots);
            spots.AddRange(f.DockOut.WorkSpots);
            spots.AddRange(f.Carts);
            foreach (var st in f.Stations) spots.AddRange(st.OperatorSpots);
            foreach (var a in spots)
            {
                Assert.IsTrue(_map.IsWalkable(a), a.ToString());
                foreach (var b in spots) Assert.IsTrue(a.Equals(b) || astar.FindPath(a, b, path), $"{a} → {b}");
            }
        }

        [Test]
        public void PathIsShortest_4Dir_AndAvoidsBlocked()
        {
            var astar = new AStar(_map);
            var path = new List<GridPos>();
            // (5,2) → (5,0): 가공기 (5,1)을 돌아가야 한다 → 4칸
            Assert.IsTrue(astar.FindPath(new GridPos(5, 2), new GridPos(5, 0), path));
            Assert.AreEqual(4, path.Count);
            var prev = new GridPos(5, 2);
            foreach (var p in path)
            {
                Assert.IsTrue(_map.IsWalkable(p));
                Assert.AreEqual(1, System.Math.Abs(p.X - prev.X) + System.Math.Abs(p.Y - prev.Y));
                prev = p;
            }
            Assert.AreEqual(new GridPos(5, 0), path[path.Count - 1]);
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
            Assert.IsFalse(new AStar(_map).FindPath(new GridPos(1, 3), new GridPos(5, 1), new List<GridPos>()));
        }

        [Test]
        public void ObjectLayer_BlocksTile_UntilCleared()
        {
            // 물건(자재 파렛트·쌓인 조립품·포장품)이 있는 칸은 걸을 수 없다 (M1 침대 공장)
            var p = new GridPos(6, 4);
            Assert.IsTrue(_map.IsWalkable(p));
            _map.SetObject(p, true);
            Assert.IsTrue(_map.IsObjectBlocked(p));
            Assert.IsFalse(_map.IsWalkable(p));
            Assert.IsFalse(new AStar(_map).FindPath(new GridPos(1, 3), p, new List<GridPos>()));
            _map.ClearObjects();
            Assert.IsTrue(_map.IsWalkable(p));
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

        [Test]
        public void NewGame_PlacesCartsAndDropSlots()
        {
            var s = Simulation.NewGame(_data, 1);
            var f = _data.Factory("tier1");
            Assert.AreEqual(f.Carts.Length, s.Carts.Count);
            Assert.IsNotNull(s.CartAt("st_cut.in"));
            Assert.IsNull(s.CartAt("material.cart"), "역할 고정: 자재 적재 자리는 가공 투입 대차를 끌고 와서 싣는 자리 (대차가 따로 없다)");
            Assert.IsNotNull(s.CartAt("st_edge.out"));
            Assert.IsNull(s.CartAt("st_pack.in"));
            Assert.AreEqual(f.Stations[2].DropSpots.Length, s.DropSlots.Count);
            foreach (var c in s.Carts) Assert.IsTrue(c.IsEmpty && c.HaulerId < 0);
        }
    }
}
