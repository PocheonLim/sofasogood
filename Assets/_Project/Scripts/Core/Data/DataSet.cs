using System.Collections.Generic;

namespace SofaSoGood.Core.Data
{
    /// <summary>로드된 모든 게임 데이터. 로드 후에는 읽기 전용으로 다룬다.</summary>
    public sealed class DataSet
    {
        public ConfigDef Config;
        public List<ProcessDef> Processes = new List<ProcessDef>();
        public List<ProductDef> Products = new List<ProductDef>();
        public List<FactoryDef> Factories = new List<FactoryDef>();
        public WorkersDef Workers;
        public List<ClientDef> Clients = new List<ClientDef>();
        public OffersDef Offers;
        public EventsDef Events;
        public BalanceDef Balance;

        /// <summary>자사 모델 사업 (models.json, M2).</summary>
        public BusinessDef Business;

        /// <summary>소매 거래처 (retailers.json, M2).</summary>
        public RetailDef Retail;

        /// <summary>자사 모델로 만든 제품 (기준 제품 + 공정 시간).</summary>
        public List<ProductDef> ModelProducts = new List<ProductDef>();

        /// <summary>직원 이름 풀 (names_{locale}.json).</summary>
        public List<string> Names = new List<string>();

        /// <summary>이름 풀의 로케일.</summary>
        public string NamesLocale;

        /// <summary>ID로 공정을 찾는다. 없으면 null.</summary>
        public ProcessDef Process(string id) => Find(Processes, id, p => p.Id);

        /// <summary>ID로 제품을 찾는다. 없으면 null.</summary>
        public ProductDef Product(string id) => Find(Products, id, p => p.Id) ?? Find(ModelProducts, id, p => p.Id);

        /// <summary>ID로 공장을 찾는다. 없으면 null.</summary>
        public FactoryDef Factory(string id) => Find(Factories, id, f => f.Id);

        /// <summary>ID로 거래처를 찾는다. 없으면 null.</summary>
        public ClientDef Client(string id) => Find(Clients, id, c => c.Id);

        /// <summary>자사 모델마다 제품을 만든다 (로드할 때 한 번). 기준 제품이 없는 모델은 건너뛴다 (검증에서 오류).</summary>
        public void BuildModelProducts()
        {
            ModelProducts.Clear();
            if (Business?.Models == null) return;
            foreach (var m in Business.Models)
            {
                var b = m == null ? null : Find(Products, m.BaseProduct, p => p.Id);
                if (b?.Route == null) continue;
                var made = b.Clone();
                made.Id = m.Id;
                made.NameKey = m.NameKey;
                made.Route = new RouteStepDef[b.Route.Length];
                for (int i = 0; i < b.Route.Length; i++)
                {
                    var st = b.Route[i];
                    if (st == null) continue;
                    double time = m.Times != null && st.Process != null && m.Times.TryGetValue(st.Process, out double t) ? t : st.BaseTime;
                    made.Route[i] = new RouteStepDef { Process = st.Process, BaseTime = time, RequiredWorkers = st.RequiredWorkers };
                }
                ModelProducts.Add(made);
            }
        }

        static T Find<T>(List<T> list, string id, System.Func<T, string> key) where T : class
        {
            if (list == null || id == null) return null;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && key(list[i]) == id) return list[i];
            return null;
        }
    }
}
