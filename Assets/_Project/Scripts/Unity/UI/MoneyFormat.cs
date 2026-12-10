using System.Globalization;
using SofaSoGood.Unity.Localization;
using SofaSoGood.Unity.View;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// 금액 표시. 화폐는 글자 없이 동전 아이콘 + 숫자다. 아이콘 스프라이트(icon_coin)가 생기기 전까지는
    /// config.currencySymbolKey의 임시 기호를 숫자 앞에 붙인다 (ui.currency.amount 형식 키).
    /// </summary>
    public static class MoneyFormat
    {
        /// <summary>동전 아이콘 스프라이트 ID.</summary>
        public const string CoinIconId = "icon_coin";

        /// <summary>동전 아이콘 아트가 있는지 (있으면 기호 대신 아이콘을 보여 준다).</summary>
        public static bool HasCoinIcon => SpriteCatalog.HasArt(CoinIconId);

        /// <summary>금액 문자열. 아이콘이 있으면 숫자만, 없으면 임시 기호 + 숫자.</summary>
        public static string Format(long amount, string symbolKey)
        {
            string number = System.Math.Abs(amount).ToString("N0", CultureInfo.InvariantCulture);
            string symbol = HasCoinIcon ? string.Empty : Loc.Get(symbolKey);
            string text = Loc.Get("ui.currency.amount", symbol, number);
            return amount < 0 ? "-" + text : text; // 음수는 기호 앞에 부호 (M1.7 정산)
        }
    }
}
