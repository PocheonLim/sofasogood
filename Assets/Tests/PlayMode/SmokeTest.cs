using System.Collections;
using NUnit.Framework;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Bootstrap;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SofaSoGood.Tests
{
    /// <summary>Boot 씬 로드 → 디버그 16배속으로 2개월 → 예외·에러 로그 없음 (SPEC 11장).</summary>
    public class SmokeTest
    {
        const float RealTimeoutSeconds = 120f;
        const int Months = 2;

        [UnityTest]
        public IEnumerator Boot_RunsTwoMonthsAt16x_WithoutErrors()
        {
            SceneManager.LoadScene("Boot");
            yield return null;
            yield return null;

            var boot = Boot.Instance;
            Assert.IsNotNull(boot, "Boot 없음");
            Assert.IsNotNull(boot.Simulation, "데이터 오류로 시뮬레이션이 시작되지 않음");
            Assert.AreEqual(1, SceneManager.GetActiveScene().rootCount, "씬 루트에는 Boot 하나만 있어야 한다");

            var cfg = boot.Simulation.Data.Config;
            boot.RequestSpeed(SpeedTable.DebugIndex(cfg));
            double target = Months * cfg.WeeksPerMonth * cfg.DaysPerWeek * cfg.SecondsPerDay;
            float start = Time.realtimeSinceStartup;
            while (boot.Simulation.State.SimTime < target)
            {
                Assert.Less(Time.realtimeSinceStartup - start, RealTimeoutSeconds, "시간 초과");
                yield return null;
            }
            Assert.AreEqual(cfg.DebugSpeed, boot.Simulation.SpeedMultiplier);
            Assert.GreaterOrEqual(boot.Simulation.State.SimTime, target);
        }
    }
}
