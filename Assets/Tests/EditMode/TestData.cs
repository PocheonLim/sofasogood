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
            // 프로젝트 루트에서 돌면 상대 경로를 쓴다 (Unity 밖 dotnet 실행기에서도 같은 파일을 읽게)
            const string local = "Assets/StreamingAssets/Data";
            string root = Directory.Exists(local) ? local : StreamingAssetsDataSource.DefaultRoot;
            foreach (var path in Directory.GetFiles(root, "*.json"))
                m.Files[Path.GetFileName(path)] = File.ReadAllText(path);
            return m;
        }
    }

    public static class TestData
    {
        /// <summary>
        /// 실제 데이터를 로드하고 테스트 시나리오용으로 바꾼다: 시작 인원 4명(가공·엣지·조립·포장, M1.7R),
        /// 무작위 고장 끔 (M1.8: 물류·판단 테스트가 수리 호출 없이 멈추지 않게. 고장은 BreakdownTests, 경제 리포트는 켜고 수리를 부른다).
        /// </summary>
        public static DataSet Load()
        {
            var d = LoadReal();
            SofaSoGood.Unity.Bootstrap.DebugScenarios.UseFourCrew(d);
            d.Events.Breakdown.DailyChancePerMachine = 0;
            d.Offers.Enabled = true; // M1 공장 테스트는 하청 제안으로 주문을 받는다 (실제 게임은 M4 이후까지 꺼 둠, M2R)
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
