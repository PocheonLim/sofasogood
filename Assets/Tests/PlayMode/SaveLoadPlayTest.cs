using System.Collections;
using NUnit.Framework;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Bootstrap;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SofaSoGood.Tests
{
    /// <summary>저장 → 불러오기 (씬 다시 읽기) → 같은 상태에서 이어서 돈다 (M1.10). 배치 모드라 saves_batch 폴더를 쓴다.</summary>
    public class SaveLoadPlayTest
    {
        [UnityTest]
        public IEnumerator SaveSlot_Load_RestartsFromSavedState()
        {
            SceneManager.LoadScene("Boot");
            yield return null;
            yield return null;
            var boot = Boot.Instance;
            Assert.IsNotNull(boot?.Simulation);
            var cfg = boot.Simulation.Data.Config;
            boot.RequestSpeed(SpeedTable.DebugIndex(cfg));
            float start = Time.realtimeSinceStartup;
            while (boot.Simulation.State.TotalDays < 3.5)
            {
                Assert.Less(Time.realtimeSinceStartup - start, 60f, "시간 초과");
                yield return null;
            }
            boot.RequestSpeed(0);
            yield return null;
            var s = boot.Simulation.State;
            Assert.IsTrue(SaveService.Save(SaveService.Manual(1), s));
            double day = s.TotalDays;
            int items = s.Items.Count, workers = s.Workers.Count;
            string company = s.CompanyName;

            var file = SaveService.Load(SaveService.Manual(1));
            Assert.IsNotNull(file);
            boot.LoadGame(file);
            yield return null;
            yield return null;
            var boot2 = Boot.Instance;
            Assert.IsNotNull(boot2?.Simulation, "불러온 뒤 시뮬레이션이 시작되지 않음");
            Assert.AreNotSame(boot, boot2);
            Assert.AreEqual(1, SceneManager.GetActiveScene().rootCount, "씬 루트에는 Boot 하나만");
            var s2 = boot2.Simulation.State;
            Assert.AreEqual(day, s2.TotalDays, 0.05, "저장한 날부터 이어서");
            Assert.AreEqual(workers, s2.Workers.Count);
            Assert.AreEqual(items, s2.Items.Count);
            Assert.AreEqual(company, s2.CompanyName);
            Assert.AreEqual(cfg.DefaultSpeedIndex, s2.SpeedIndex, "불러오면 기본 배속");
            SaveService.Delete(SaveService.Manual(1));
        }
    }
}
