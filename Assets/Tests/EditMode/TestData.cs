using System.Collections.Generic;
using System.IO;
using SofaSoGood.Core.Data;
using SofaSoGood.Unity.Data;

namespace SofaSoGood.Tests
{
    /// <summary>테스트용 데이터: 실제 StreamingAssets 파일을 메모리에 읽고 일부를 바꿔 쓴다.</summary>
    public sealed class MemoryDataSource : IDataSource
    {
        public readonly Dictionary<string, string> Files = new Dictionary<string, string>();

        public bool TryReadText(string fileName, out string text) => Files.TryGetValue(fileName, out text) && text != null;

        /// <summary>실제 데이터 폴더의 모든 JSON을 복사한다.</summary>
        public static MemoryDataSource FromProject()
        {
            var m = new MemoryDataSource();
            foreach (var path in Directory.GetFiles(StreamingAssetsDataSource.DefaultRoot, "*.json"))
                m.Files[Path.GetFileName(path)] = File.ReadAllText(path);
            return m;
        }
    }

    public static class TestData
    {
        /// <summary>실제 데이터를 로드하고 시작 인원만 테스트 시나리오용 4명(가공·엣지·조립·포장)으로 바꾼다 (M1.7R).</summary>
        public static DataSet Load()
        {
            var d = LoadReal();
            SofaSoGood.Unity.Bootstrap.DebugScenarios.UseFourCrew(d);
            return d;
        }

        /// <summary>실제 데이터를 그대로 로드한다 (새 게임 시작 인원 = config).</summary>
        public static DataSet LoadReal()
        {
            var r = DataLoader.Load(MemoryDataSource.FromProject(), "ko");
            if (!r.Ok) throw new System.Exception("데이터 오류: " + string.Join("\n", r.Errors));
            return r.Data;
        }
    }
}
