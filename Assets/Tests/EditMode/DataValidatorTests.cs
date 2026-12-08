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
        public void ZeroSlots()
        {
            _d.Factory("tier1").Stations[0].Slots = 0;
            AssertHas(DataErrorCodes.OutOfRange, DataLoader.FactoriesFile, "slots");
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
            _d.Factory("tier1").Stations[3].Pos = new GridPos(9, 2);
            _d.Factory("tier1").Stations[3].Footprint = new GridPos(2, 1);
            AssertHas(DataErrorCodes.OutOfGrid, DataLoader.FactoriesFile, "st_pack");
        }

        [Test]
        public void WorkSpotOnBlockedTile()
        {
            _d.Factory("tier1").Stations[0].WorkSpots[0] = new GridPos(4, 3); // 엣지 스테이션 칸
            AssertHas(DataErrorCodes.Overlap, DataLoader.FactoriesFile, "st_cut");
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
            _d.Product("bed_headboard").Route[1].RequiredWorkers = 3;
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
