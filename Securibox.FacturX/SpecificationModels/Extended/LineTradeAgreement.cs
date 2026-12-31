using System.Xml.Serialization;

namespace Securibox.FacturX.SpecificationModels.Extended
{
    public class LineTradeAgreement
    {
        public EN16931.ReferencedDocumentEN16931 BuyerOrderReferencedDocument { get; set; }
        public EN16931.ReferencedDocumentEN16931 QuotationReferencedDocument { get; set; }
        public EN16931.ReferencedDocumentEN16931 ContractReferencedDocument { get; set; }

        [XmlElement]
        public ReferencedDocumentExtended[] AdditionalReferencedDocument { get; set; }

        /// <summary>
        /// All gross prices of the line: at most one without a type code, plus typed prices.
        /// </summary>
        [XmlElement("GrossPriceProductTradePrice")]
        public TradePrice[] GrossPriceProductTradePrices { get; set; }

        /// <summary>
        /// All net prices of the line: the applied price (without a type code), plus typed prices.
        /// </summary>
        [XmlElement("NetPriceProductTradePrice")]
        public TradePrice[] NetPriceProductTradePrices { get; set; }

        /// <summary>
        /// The gross price without a type code. Setting it leaves the typed prices of
        /// <see cref="GrossPriceProductTradePrices"/> unchanged.
        /// </summary>
        [XmlIgnore]
        public TradePrice GrossPriceProductTradePrice
        {
            get => GetUntypedPrice(GrossPriceProductTradePrices);
            set =>
                GrossPriceProductTradePrices = ReplaceUntypedPrice(
                    GrossPriceProductTradePrices,
                    value
                );
        }

        /// <summary>
        /// The net price applied to the item, i.e. the one without a type code. Setting it leaves
        /// the typed prices of <see cref="NetPriceProductTradePrices"/> unchanged.
        /// </summary>
        [XmlIgnore]
        public TradePrice NetPriceProductTradePrice
        {
            get => GetUntypedPrice(NetPriceProductTradePrices);
            set =>
                NetPriceProductTradePrices = ReplaceUntypedPrice(NetPriceProductTradePrices, value);
        }

        [XmlElement]
        public EN16931.ReferencedDocumentEN16931[] UltimateCustomerOrderReferencedDocument { get; set; }
        public TradePrice EffectiveNetProductTradePrice { get; set; }

        private static bool IsUntyped(TradePrice price) => string.IsNullOrEmpty(price.TypeCode);

        private static TradePrice GetUntypedPrice(TradePrice[] prices) =>
            prices?.FirstOrDefault(IsUntyped)!;

        private static TradePrice[] ReplaceUntypedPrice(TradePrice[] prices, TradePrice price)
        {
            var typedPrices = (prices ?? []).Where(p => !IsUntyped(p));

            return price == null ? typedPrices.ToArray() : [price, .. typedPrices];
        }
    }
}
