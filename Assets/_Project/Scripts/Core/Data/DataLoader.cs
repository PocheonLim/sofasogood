using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace SofaSoGood.Core.Data
{
    /// <summary>로드 결과. Errors가 비어 있어야 Data를 쓸 수 있다.</summary>
    public sealed class DataLoadResult
    {
        /// <summary>로드된 데이터 (오류가 있어도 읽은 만큼 채워져 있다).</summary>
        public DataSet Data;

        /// <summary>로드·검증 오류 목록.</summary>
        public List<DataError> Errors = new List<DataError>();

        /// <summary>오류 없이 로드되었는지.</summary>
        public bool Ok => Errors.Count == 0;
    }

    /// <summary>IDataSource에서 SPEC 6장의 JSON을 읽어 DataSet을 만들고 검증한다.</summary>
    public static class DataLoader
    {
        public const string ConfigFile = "config.json";
        public const string ProcessesFile = "processes.json";
        public const string ProductsFile = "products.json";
        public const string FactoriesFile = "factories.json";
        public const string WorkersFile = "workers.json";
        public const string ClientsFile = "clients.json";
        public const string OffersFile = "offers.json";
        public const string EventsFile = "events.json";
        public const string BalanceFile = "balance.json";
        public const string ModelsFile = "models.json";
        public const string RetailersFile = "retailers.json";

        static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            MissingMemberHandling = MissingMemberHandling.Error,
            NullValueHandling = NullValueHandling.Include,
        };

        /// <summary>이름 풀 파일 이름 (예: names_ko.json).</summary>
        public static string NamesFile(string namePoolKey, string locale) => $"{namePoolKey}_{locale}.json";

        /// <summary>모든 파일을 읽고 검증한다. 하나라도 실패하면 Errors에 담는다.</summary>
        public static DataLoadResult Load(IDataSource source, string locale)
        {
            var r = new DataLoadResult { Data = new DataSet() };
            var d = r.Data;
            d.Config = Read<ConfigDef>(source, ConfigFile, r.Errors);
            d.Processes = Read<List<ProcessDef>>(source, ProcessesFile, r.Errors) ?? new List<ProcessDef>();
            d.Products = Read<List<ProductDef>>(source, ProductsFile, r.Errors) ?? new List<ProductDef>();
            d.Factories = Read<List<FactoryDef>>(source, FactoriesFile, r.Errors) ?? new List<FactoryDef>();
            d.Workers = Read<WorkersDef>(source, WorkersFile, r.Errors);
            d.Clients = Read<List<ClientDef>>(source, ClientsFile, r.Errors) ?? new List<ClientDef>();
            d.Offers = Read<OffersDef>(source, OffersFile, r.Errors);
            d.Events = Read<EventsDef>(source, EventsFile, r.Errors);
            d.Balance = Read<BalanceDef>(source, BalanceFile, r.Errors);
            d.Business = Read<BusinessDef>(source, ModelsFile, r.Errors);
            d.Retail = Read<RetailDef>(source, RetailersFile, r.Errors);
            d.BuildModelProducts();
            if (d.Workers != null && !string.IsNullOrEmpty(d.Workers.NamePoolKey))
            {
                d.NamesLocale = locale;
                d.Names = Read<List<string>>(source, NamesFile(d.Workers.NamePoolKey, locale), r.Errors) ?? new List<string>();
            }

            // 파싱이 된 경우에만 참조 검증 (파싱 실패 파일은 이미 오류가 있다)
            r.Errors.AddRange(DataValidator.Validate(d));
            return r;
        }

        /// <summary>파일 하나를 읽어 역직렬화한다. 실패하면 오류를 추가하고 default를 돌려준다.</summary>
        public static T Read<T>(IDataSource source, string file, List<DataError> errors) where T : class
        {
            if (!source.TryReadText(file, out var text))
            {
                errors.Add(new DataError(DataErrorCodes.MissingFile, file));
                return null;
            }
            try
            {
                var v = JsonConvert.DeserializeObject<T>(text, Settings);
                if (v == null) errors.Add(new DataError(DataErrorCodes.Empty, file));
                return v;
            }
            catch (Exception e) when (e is JsonException || e is FormatException || e is OverflowException || e is InvalidCastException)
            {
                errors.Add(new DataError(DataErrorCodes.Parse, file, "", e.Message));
                return null;
            }
        }
    }
}
