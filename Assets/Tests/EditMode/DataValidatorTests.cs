using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Tests
{
    public class DataValidatorTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.Load();

        void AssertHas(string code, string file, string whereContains = null)
        {
            var errors = DataValidator.Validate(_d);
            Assert.IsTrue(errors.Any(e => e.Code == code && e.File == file && (whereContains == null || e.Where.Contains(whereContains))),
                $"{code} {file} {whereContains} 없음. 실제:\n" + string.Join("\n", errors));
        }

        [Test]
        public void ValidData_HasNoErrors() => Assert.IsEmpty(DataValidator.Validate(_d));

        [Test]
        public void UnknownProcessInRoute()
        {
            _d.Product("nightstand").Route[0].Process = "paint";
            AssertHas(DataErrorCodes.UnknownRef, DataLoader.ProductsFile, "nightstand");
        }

        [Test]
        public void DuplicateProductId()
        {
            _d.Product("bookshelf").Id = "nightstand";
            AssertHas(DataErrorCodes.DuplicateId, DataLoader.ProductsFile);
        }

        [Test]
        public void NoOperatorSpots()
        {
            _d.Factory("tier1").Stations[0].OperatorSpots = new GridPos[0];
            AssertHas(DataErrorCodes.Empty, DataLoader.FactoriesFile, "operatorSpots");
        }

        [Test]
        public void StationOverlap()
        {
            _d.Factory("tier1").Stations[1].Pos = _d.Factory("tier1").Stations[0].Pos;
            AssertHas(DataErrorCodes.Overlap, DataLoader.FactoriesFile);
        }

        [Test]
        public void StationOutOfGrid()
        {
            _d.Factory("tier1").Stations[3].Pos = new GridPos(13, 3);
            _d.Factory("tier1").Stations[3].Footprint = new GridPos(2, 1);
            AssertHas(DataErrorCodes.OutOfGrid, DataLoader.FactoriesFile, "st_pack");
        }

        [Test]
        public void WorkSpotOnBlockedTile()
        {
            _d.Factory("tier1").Stations[0].OperatorSpots[0] = new GridPos(10, 1); // 엣지 기계 칸
            AssertHas(DataErrorCodes.Overlap, DataLoader.FactoriesFile, "st_cut");
        }

        [Test]
        public void CartSpotOnMachine()
        {
            _d.Factory("tier1").Stations[0].OutputCart = new GridPos(10, 1); // 엣지 기계 칸
            AssertHas(DataErrorCodes.Overlap, DataLoader.FactoriesFile, "st_cut].outputCart");
        }

        [Test]
        public void OperatorSpot_OnlySides8And2()
        {
            var asm = _d.Factory("tier1").Stations[2];
            asm.OperatorSpots[0] = new GridPos(asm.Pos.X - 1, asm.Pos.Y); // 키패드 4
            AssertHas(DataErrorCodes.BadRange, DataLoader.FactoriesFile, "st_asm].operatorSpots[0]");
            asm.OperatorSpots[0] = new GridPos(asm.Pos.X - 1, asm.Pos.Y - 1); // 대각선 7
            AssertHas(DataErrorCodes.BadRange, DataLoader.FactoriesFile, "st_asm].operatorSpots[0]");
        }

        [Test]
        public void OperatorSpot_NotOnAllowedSide()
        {
            var cut = _d.Factory("tier1").Stations[0];
            CollectionAssert.AreEqual(new[] { 2 }, cut.OperatorSides);
            cut.OperatorSpots[0] = new GridPos(cut.Pos.X, cut.Pos.Y - 1); // 8은 허용하지 않은 변
            AssertHas(DataErrorCodes.BadRange, DataLoader.FactoriesFile, "st_cut].operatorSpots[0]");
        }

        [Test]
        public void OperatorSides_Only8Or2()
        {
            _d.Factory("tier1").Stations[0].OperatorSides = new[] { 4 };
            AssertHas(DataErrorCodes.OutOfRange, DataLoader.FactoriesFile, "st_cut].operatorSides[0]");
            _d.Factory("tier1").Stations[0].OperatorSides = null;
            AssertHas(DataErrorCodes.Empty, DataLoader.FactoriesFile, "st_cut].operatorSides");
        }

        [Test]
        public void OutboundCell_TooCloseToPackTable()
        {
            _d.Factory("tier1").Outbound.Cells[0] = new GridPos(5, 5); // 포장대 대각선 옆
            AssertHas(DataErrorCodes.BadRange, DataLoader.FactoriesFile, "outbound.cells[0]");
        }

        [Test]
        public void PlacementSpotsOverlap()
        {
            _d.Factory("tier1").Outbound.Cells[0] = new GridPos(5, 6); // 포장 완료 대차 자리
            // 출고 칸을 먼저 놓으므로 나중에 놓는 포장 완료 대차 자리에서 겹침이 보고된다
            AssertHas(DataErrorCodes.Overlap, DataLoader.FactoriesFile, "st_pack].outputCart");
        }

        [Test]
        public void OperatorSpotDiagonal_IsError()
        {
            // 작업 자리는 작업대와 앞뒤좌우로 붙어야 한다 (키패드 2·4·6·8). 대각선(키패드 9)은 오류
            var pack = _d.Factory("tier1").Stations[3];
            pack.OperatorSpots[0] = new GridPos(pack.Pos.X + 1, pack.Pos.Y - 1);
            AssertHas(DataErrorCodes.BadRange, DataLoader.FactoriesFile, "st_pack].operatorSpots[0]");
        }

        [Test]
        public void HandlingMustBeOneOrTwo()
        {
            _d.Product("bed").Handling.DropPacked = 3;
            AssertHas(DataErrorCodes.OutOfRange, DataLoader.ProductsFile, "[bed].handling");
        }

        [Test]
        public void AssembledStackCapPositive()
        {
            _d.Product("bed").AssembledStackCap = 0;
            AssertHas(DataErrorCodes.OutOfRange, DataLoader.ProductsFile, "[bed].loadCap[assembled].floor");
        }

        [Test]
        public void StageCellOnMachine()
        {
            _d.Factory("tier1").MaterialIn.StageCells[0] = new GridPos(4, 1); // 가공 기계 칸
            AssertHas(DataErrorCodes.Overlap, DataLoader.FactoriesFile, "stageCells[0]");
        }

        [Test]
        public void CartStartMustBeCartSpot()
        {
            _d.Factory("tier1").Carts[0] = new GridPos(0, 0); // 파렛트 자리
            AssertHas(DataErrorCodes.UnknownRef, DataLoader.FactoriesFile, "carts[0]");
        }

        [Test]
        public void TwoCartsOnOneSpot()
        {
            var f = _d.Factory("tier1");
            f.Carts[1] = f.Carts[0];
            AssertHas(DataErrorCodes.Overlap, DataLoader.FactoriesFile, "carts[1]");
        }

        [Test]
        public void InputNeedsExactlyOneSource()
        {
            _d.Factory("tier1").Stations[3].InputCart = new GridPos(5, 5);
            AssertHas(DataErrorCodes.BadRange, DataLoader.FactoriesFile, "st_pack].inputCart/inputFrom");
        }

        [Test]
        public void OutputNeedsExactlyOneTarget()
        {
            _d.Factory("tier1").Stations[2].OutputCart = new GridPos(7, 4);
            AssertHas(DataErrorCodes.BadRange, DataLoader.FactoriesFile, "st_asm].outputCart/dropSpots");
        }

        [Test]
        public void InputFromNeedsDropSpots()
        {
            _d.Factory("tier1").Stations[3].InputFrom = "st_edge";
            AssertHas(DataErrorCodes.Empty, DataLoader.FactoriesFile, "st_edge].dropSpots");
        }

        [Test]
        public void UnreachableSpot()
        {
            // 출고 작업 자리를 오른쪽 아래 구석 (13,8)로 옮기고 이웃 (12,8)·(13,7)을 벽으로 막는다
            var f = _d.Factory("tier1");
            f.Outbound.WorkSpots = new[] { new GridPos(13, 8) };
            f.Walls = new[] { new GridPos(12, 8), new GridPos(13, 7) };
            AssertHas(DataErrorCodes.Unreachable, DataLoader.FactoriesFile, "outbound.workSpots");
        }

        [Test]
        public void MissingCartCapForStage()
        {
            _d.Product("bookshelf").LoadCap.Remove("edged");
            AssertHas(DataErrorCodes.MissingId, DataLoader.ProductsFile, "bookshelf");
        }

        [Test]
        public void PullMinLoadRange()
        {
            _d.Balance.Logistics.PullMinLoad = 1.5;
            AssertHas(DataErrorCodes.OutOfRange, DataLoader.BalanceFile, "pullMinLoad");
        }

        [Test]
        public void TruckPosInsideGrid()
        {
            _d.Factory("tier1").DockOut.TruckPos = new GridPos(5, 5);
            AssertHas(DataErrorCodes.OutOfRange, DataLoader.FactoriesFile, "truckPos");
        }

        [Test]
        public void RouteNeedsMoreWorkersThanAnyStationHas()
        {
            _d.Product("bed").Route[1].RequiredWorkers = 3;
            AssertHas(DataErrorCodes.MissingId, DataLoader.FactoriesFile, "stations");
        }

        [Test]
        public void ClientUnknownProduct()
        {
            _d.Client("client_a").Products["sofa"] = 1;
            AssertHas(DataErrorCodes.UnknownRef, DataLoader.ClientsFile, "client_a");
        }

        [Test]
        public void ClientBadQtyRange()
        {
            _d.Client("client_b").Qty = new IntRange(8, 4);
            AssertHas(DataErrorCodes.BadRange, DataLoader.ClientsFile, "qty");
        }

        [Test]
        public void UnknownStartFactory()
        {
            _d.Config.StartFactory = "tier9";
            AssertHas(DataErrorCodes.UnknownRef, DataLoader.ConfigFile, "startFactory");
        }

        [Test]
        public void RentMissingForFactory()
        {
            _d.Config.RentPerMonth.Remove("tier1");
            AssertHas(DataErrorCodes.MissingId, DataLoader.ConfigFile, "rentPerMonth");
        }

        [Test]
        public void ProbabilityOutOfRange()
        {
            _d.Events.Breakdown.DailyChancePerMachine = 1.5;
            AssertHas(DataErrorCodes.OutOfRange, DataLoader.EventsFile, "dailyChancePerMachine");
        }

        [Test]
        public void StatRangeInverted()
        {
            _d.Workers.StatMin = 70;
            AssertHas(DataErrorCodes.BadRange, DataLoader.WorkersFile);
        }

        [Test]
        public void EmptyNamePool()
        {
            _d.Names.Clear();
            AssertHas(DataErrorCodes.Empty, "names_ko.json");
        }
    }
}
