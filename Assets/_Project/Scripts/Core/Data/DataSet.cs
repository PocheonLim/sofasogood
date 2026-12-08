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

        /// <summary>직원 이름 풀 (names_{locale}.json).</summary>
        public List<string> Names = new List<string>();

        /// <summary>이름 풀의 로케일.</summary>
        public string NamesLocale;

        /// <summary>ID로 공정을 찾는다. 없으면 null.</summary>
        public ProcessDef Process(string id) => Find(Processes, id, p => p.Id);

        /// <summary>ID로 제품을 찾는다. 없으면 null.</summary>
        public ProductDef Product(string id) => Find(Products, id, p => p.Id);

        /// <summary>ID로 공장을 찾는다. 없으면 null.</summary>
        public FactoryDef Factory(string id) => Find(Factories, id, f => f.Id);

        /// <summary>ID로 거래처를 찾는다. 없으면 null.</summary>
        public ClientDef Client(string id) => Find(Clients, id, c => c.Id);

        static T Find<T>(List<T> list, string id, System.Func<T, string> key) where T : class
        {
            if (list == null || id == null) return null;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && key(list[i]) == id) return list[i];
            return null;
        }
    }
}
