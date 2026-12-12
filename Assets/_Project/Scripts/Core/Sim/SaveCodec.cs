using System;
using Newtonsoft.Json;
using SofaSoGood.Core.Model;

namespace SofaSoGood.Core.Sim
{
    /// <summary>세이브 파일 내용 (SPEC 7.9). rngState는 state.Rng와 같은 값이고, 로드할 때 이것으로 덮는다.</summary>
    [Serializable]
    public sealed class SaveFile
    {
        /// <summary>세이브 형식 버전. M1은 1, M2(자사 모델)는 2, M2R(도매)은 3, M2R2·M4(가구점 실적, 자재 트럭 몫)는 4.</summary>
        public int Version;

        /// <summary>저장한 게임 시각 (누적 일수).</summary>
        public double SavedAtGameDay;

        /// <summary>난수 상태.</summary>
        public RngState RngState;

        /// <summary>게임 상태 전체.</summary>
        public GameState State;
    }

    /// <summary>세이브 직렬화 (Newtonsoft JSON). 파일 입출력은 Unity 쪽(SaveService)이 한다.</summary>
    public static class SaveCodec
    {
        /// <summary>지금 세이브 형식 버전.</summary>
        public const int CurrentVersion = 4;

        /// <summary>변환해서 읽을 수 있는 가장 옛 버전 (M2R = 3). 그보다 옛 세이브는 읽지 않는다.</summary>
        public const int MinVersion = 3;

        /// <summary>호환되지 않는(옛 버전) 세이브의 오류 문자열. 출시 전이라 M2R 이전은 변환하지 않는다.</summary>
        public const string IncompatibleError = "incompatible";

        static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            NullValueHandling = NullValueHandling.Include,
            ObjectCreationHandling = ObjectCreationHandling.Replace, // 기본값으로 만든 리스트 위에 덧붙이지 않게
            FloatFormatHandling = FloatFormatHandling.String,
            MissingMemberHandling = MissingMemberHandling.Ignore,
        };

        /// <summary>상태를 세이브 JSON으로 만든다.</summary>
        public static string Serialize(GameState s)
        {
            var file = new SaveFile { Version = CurrentVersion, SavedAtGameDay = s.TotalDays, RngState = s.Rng.Clone(), State = s };
            return JsonConvert.SerializeObject(file, Settings);
        }

        /// <summary>세이브 JSON을 읽는다. 버전이 다르면(옛 버전 포함) 읽지 않는다. 읽을 수 없으면 null과 이유 (옛 버전은 IncompatibleError).</summary>
        public static SaveFile Deserialize(string json, out string error)
        {
            error = null;
            // 버전부터 본다: 옛 형식은 구조가 달라 통째로 읽다가 실패할 수 있다
            try
            {
                var head = Newtonsoft.Json.Linq.JObject.Parse(json);
                int v = head.Value<int?>("Version") ?? 0;
                if (v < MinVersion) { error = IncompatibleError; return null; }
            }
            catch (JsonException e) { error = e.Message; return null; }
            SaveFile file;
            try { file = JsonConvert.DeserializeObject<SaveFile>(json, Settings); }
            catch (JsonException e) { error = e.Message; return null; }
            if (file == null || file.State == null) { error = "empty"; return null; }
            if (file.Version > CurrentVersion) { error = "version " + file.Version; return null; }
            if (file.Version < MinVersion) { error = IncompatibleError; return null; }
            if (file.Version < 4) MigrateFrom3(file.State);
            file.Version = CurrentVersion;
            if (file.RngState != null) file.State.Rng = file.RngState.Clone();
            return file;
        }

        /// <summary>
        /// M2R(3) → 4: 가구점 실적(매출·완료·납기 지킴·최근 주문)을 남아 있는 주문 기록으로 채운다.
        /// 자재 트럭 몫(Truck.Shares)은 비어 있으면 OrderId·Remaining 그대로 쓰므로 바꿀 것이 없다.
        /// 흩어진 같은 가구점 주문 묶음은 다음 스텝의 OrderPriority.Refresh가 모은다.
        /// </summary>
        static void MigrateFrom3(GameState s)
        {
            for (int i = 0; i < s.Orders.Count; i++)
            {
                var o = s.Orders[i];
                if (o.Kind != OrderKind.Retail) continue;
                RetailerState r = null;
                foreach (var x in s.Retailers) if (x.RetailerId == o.ClientId) r = x;
                if (r == null) continue;
                int accepted = (int)o.AcceptedDay;
                if (accepted >= r.LastOrderDay) { r.LastOrderDay = accepted; r.LastOrderModel = o.ProductId; r.LastOrderQty = o.Qty; }
                if (o.State != OrderState.Done) continue;
                r.Revenue += o.Paid;
                r.Done++;
                if (o.LateDays <= 0) r.OnTime++;
                int done = o.PickupDay + o.LateDays;
                if (done > r.LastDoneDay) r.LastDoneDay = done;
            }
        }

        /// <summary>상태의 결정론 비교용 지문 (세이브 JSON 그대로).</summary>
        public static string Fingerprint(GameState s) => JsonConvert.SerializeObject(s, Settings);
    }
}
