using System;
using System.IO;
using SofaSoGood.Core.Sim;
using UnityEngine;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>
    /// 세이브 파일 입출력 (M1.10, SPEC 7.9): persistentDataPath/saves/에 자동 저장 1개(auto) + 수동 슬롯 3개(slot1~3).
    /// 배치 모드(테스트·캡처)는 saves_batch/를 써서 플레이어 세이브를 건드리지 않는다. 쓰기는 임시 파일 → 바꿔치기.
    /// </summary>
    public static class SaveService
    {
        /// <summary>자동 저장 슬롯 이름.</summary>
        public const string AutoSlot = "auto";

        /// <summary>수동 슬롯 수.</summary>
        public const int ManualSlots = 3;

        /// <summary>수동 슬롯 이름 (1부터).</summary>
        public static string Manual(int n) => "slot" + n;

        /// <summary>세이브 폴더.</summary>
        public static string Folder => Path.Combine(Application.persistentDataPath, Application.isBatchMode ? "saves_batch" : "saves");

        static string PathOf(string slot) => Path.Combine(Folder, slot + ".json");

        /// <summary>슬롯에 파일이 있는지.</summary>
        public static bool Exists(string slot) => File.Exists(PathOf(slot));

        /// <summary>상태를 슬롯에 저장한다. 실패하면 false (로그에 경고).</summary>
        public static bool Save(string slot, GameState state)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string path = PathOf(slot), tmp = path + ".tmp";
                File.WriteAllText(tmp, SaveCodec.Serialize(state));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Save] {slot} 저장 실패: {e.Message}");
                return false;
            }
        }

        /// <summary>슬롯을 읽는다. 없거나 읽을 수 없으면 null.</summary>
        public static SaveFile Load(string slot) => Load(slot, out _);

        /// <summary>슬롯을 읽는다. 없거나 읽을 수 없으면 null. 이전 버전 세이브면 incompatible이 true (출시 전이라 변환하지 않는다, M2R).</summary>
        public static SaveFile Load(string slot, out bool incompatible)
        {
            incompatible = false;
            string path = PathOf(slot);
            if (!File.Exists(path)) return null;
            try
            {
                var file = SaveCodec.Deserialize(File.ReadAllText(path), out string error);
                incompatible = error == SaveCodec.IncompatibleError;
                if (file == null && !incompatible) Debug.LogWarning($"[Save] {slot} 읽기 실패: {error}");
                return file;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Save] {slot} 읽기 실패: {e.Message}");
                return null;
            }
        }

        /// <summary>슬롯 파일을 지운다 (테스트·캡처 준비용).</summary>
        public static void Delete(string slot)
        {
            string path = PathOf(slot);
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
