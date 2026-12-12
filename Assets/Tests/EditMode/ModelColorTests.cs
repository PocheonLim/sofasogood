using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Tests
{
    /// <summary>M2R2: 모델마다 데이터로 표시 색이 있고, 서로 다르다.</summary>
    public class ModelColorTests
    {
        [Test]
        public void EveryModel_HasDistinctHexColor()
        {
            var d = TestData.LoadReal();
            var seen = new HashSet<string>();
            foreach (var m in d.Business.Models)
            {
                Assert.IsTrue(DataValidator.IsHexColor(m.Color), m.Id + " color=" + m.Color);
                Assert.IsTrue(seen.Add(m.Color.ToUpperInvariant()), "색이 겹친다: " + m.Id);
            }
        }

        [Test]
        public void BadColor_IsRejected()
        {
            var d = TestData.LoadReal();
            d.Business.Models[0].Color = "red";
            Assert.IsTrue(DataValidator.Validate(d).Any(e => e.File == DataLoader.ModelsFile && e.Where.EndsWith(".color")));
            d.Business.Models[0].Color = null;
            Assert.IsTrue(DataValidator.Validate(d).Any(e => e.File == DataLoader.ModelsFile && e.Code == DataErrorCodes.Empty));
        }
    }
}
