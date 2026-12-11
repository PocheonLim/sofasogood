using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using NUnit.Framework;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Tests
{
    /// <summary>데이터와 코드에 나오는 Localization 키가 ko 원본에 모두 있는지 확인한다.</summary>
    public class LocalizationKeyTests
    {
        const string SourcePath = "Assets/_Project/Localization/Source/ko.json";

        static HashSet<string> LoadKeys()
        {
            var src = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(SourcePath));
            var keys = new HashSet<string>();
            foreach (var table in src.Values)
                foreach (var kv in table)
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(kv.Value), $"빈 문자열: {kv.Key}");
                    Assert.IsTrue(keys.Add(kv.Key), $"중복 키: {kv.Key}");
                }
            return keys;
        }

        [Test]
        public void DataNameKeys_Exist()
        {
            var keys = LoadKeys();
            var d = TestData.Load();
            var missing = new List<string>();
            void Check(string k) { if (!keys.Contains(k)) missing.Add(k); }
            foreach (var p in d.Processes) Check(p.NameKey);
            foreach (var p in d.Products) Check(p.NameKey);
            foreach (var m in d.Business.Models) Check(m.NameKey);
            foreach (var r in d.Retail.Retailers) Check(r.NameKey);
            foreach (var f in d.Factories) Check(f.NameKey);
            foreach (var c in d.Clients) Check(c.NameKey);
            Check(d.Config.CurrencySymbolKey);
            Assert.IsEmpty(missing, string.Join(", ", missing));
        }

        [Test]
        public void KeysUsedInCode_Exist()
        {
            var keys = LoadKeys();
            var missing = new List<string>();
            var rx = new Regex("Loc\\.Get\\(\\s*\"([a-z0-9_.]+)\"");
            foreach (var file in Directory.GetFiles("Assets/_Project/Scripts", "*.cs", SearchOption.AllDirectories))
                foreach (Match m in rx.Matches(File.ReadAllText(file)))
                    if (!keys.Contains(m.Groups[1].Value)) missing.Add($"{m.Groups[1].Value} ({Path.GetFileName(file)})");
            Assert.IsEmpty(missing, string.Join(", ", missing));
        }

        [Test]
        public void DataErrorCodes_Exist()
        {
            var keys = LoadKeys();
            foreach (var f in typeof(DataErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                Assert.IsTrue(keys.Contains((string)f.GetValue(null)), $"키 없음: {f.GetValue(null)}");
            foreach (var f in typeof(SofaSoGood.Core.Systems.CartIssue).GetFields(BindingFlags.Public | BindingFlags.Static))
                Assert.IsTrue(keys.Contains("notice.cart_reject." + f.GetValue(null)), $"키 없음: {f.GetValue(null)}");
            foreach (var k in new[] { "ui.error.data.title", "ui.error.data.hint", "ui.error.data.more" })
                Assert.IsTrue(keys.Contains(k), $"키 없음: {k}");
        }
    }
}
