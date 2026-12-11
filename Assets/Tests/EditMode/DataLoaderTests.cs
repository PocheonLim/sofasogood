using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Tests
{
    public class DataLoaderTests
    {
        [Test]
        public void ProjectData_LoadsWithoutErrors()
        {
            var r = DataLoader.Load(MemoryDataSource.FromProject(), "ko");
            Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
            var d = r.Data;
            Assert.AreEqual(4, d.Processes.Count);
            Assert.AreEqual(3, d.Products.Count);
            Assert.AreEqual(14, d.Factory("tier1").GridW);
            Assert.AreEqual(9, d.Factory("tier1").GridH);
            var bed = d.Product("bed");
            Assert.AreEqual(1, bed.Need(HandlingStep.LoadAssemble), "엣지 끝난 부재를 조립대에 올리기는 1인");
            Assert.AreEqual(2, bed.Need(HandlingStep.DropAssembled), "조립 완료 침대 내려놓기는 2인");
            Assert.AreEqual(2, bed.Need(HandlingStep.LoadPack), "포장대에 올리기는 2인");
            Assert.AreEqual(2, bed.Need(HandlingStep.DropPacked), "포장 완료 침대 내려놓기는 2인");
            Assert.AreEqual(7, bed.AssembledStackCap);
            Assert.AreEqual(2, bed.Need(HandlingStep.LoadTruck), "침대 상차는 2인");
            Assert.AreEqual(1, d.Product("nightstand").Need(HandlingStep.DropPacked), "협탁은 모두 1인");
            Assert.AreEqual(2, d.Balance.Logistics.PrestageMaxCarts);
            Assert.AreEqual(11, d.Factory("tier1").Carts.Length);
            Assert.AreEqual(new GridPos(-1, 0), d.Factory("tier1").MaterialIn.TruckPos);
            Assert.AreEqual(new IntRange(400, 480).Max, d.Product("bed").SubcontractFee.Max);
            Assert.AreEqual(2, d.Product("bed").Route[2].RequiredWorkers, "침대 조립은 2인 작업");
            Assert.AreEqual(1, d.Client("client_a").Products["bed"]);
            Assert.AreEqual(0, d.Client("client_a").Products["nightstand"], "협탁 데이터는 남기고 주문하지 않음 (가중치 0)");
            Assert.AreEqual(0.05, d.Config.SimStep);
            Assert.AreEqual(600, d.Config.RentPerMonth["tier1"]);
            Assert.Greater(d.Names.Count, 0);
        }

        [Test]
        public void MissingFile_IsReported()
        {
            var src = MemoryDataSource.FromProject();
            src.Files.Remove(DataLoader.BalanceFile);
            var r = DataLoader.Load(src, "ko");
            Assert.IsTrue(r.Errors.Any(e => e.Code == DataErrorCodes.MissingFile && e.File == DataLoader.BalanceFile));
        }

        [Test]
        public void MissingNamesFile_ForLocale_IsReported()
        {
            var r = DataLoader.Load(MemoryDataSource.FromProject(), "xx");
            Assert.IsTrue(r.Errors.Any(e => e.Code == DataErrorCodes.MissingFile && e.File == "names_xx.json"));
        }

        [Test]
        public void BrokenJson_IsParseError()
        {
            var src = MemoryDataSource.FromProject();
            src.Files[DataLoader.OffersFile] = "{ \"meanDaysBetweenOffers\": ";
            var r = DataLoader.Load(src, "ko");
            Assert.IsTrue(r.Errors.Any(e => e.Code == DataErrorCodes.Parse && e.File == DataLoader.OffersFile));
        }

        [Test]
        public void UnknownField_IsParseError()
        {
            var src = MemoryDataSource.FromProject();
            src.Files[DataLoader.BalanceFile] = "{ \"understaffMultiplier\": 3, \"overstaffBonusPerWorker\": 0.25, \"handoffSeconds\": 0.4, \"typo\": 1 }";
            var r = DataLoader.Load(src, "ko");
            Assert.IsTrue(r.Errors.Any(e => e.Code == DataErrorCodes.Parse && e.File == DataLoader.BalanceFile));
        }

        [Test]
        public void BadGridPos_IsParseError()
        {
            var src = MemoryDataSource.FromProject();
            src.Files[DataLoader.FactoriesFile] = src.Files[DataLoader.FactoriesFile].Replace("\"truckPos\": [-1, 0]", "\"truckPos\": [-1]");
            var r = DataLoader.Load(src, "ko");
            Assert.IsTrue(r.Errors.Any(e => e.Code == DataErrorCodes.Parse && e.File == DataLoader.FactoriesFile));
        }
    }
}
