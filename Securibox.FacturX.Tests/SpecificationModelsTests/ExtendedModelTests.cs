using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using NUnit.Framework;
using Securibox.FacturX.Models.Enums;
using Securibox.FacturX.SpecificationModels.EN16931;
using Securibox.FacturX.SpecificationModels.Minimum;
using Extended = Securibox.FacturX.SpecificationModels.Extended;

namespace Securibox.FacturX.Tests.SpecificationModelsTests
{
    internal class ExtendedModelTests
    {
        private static readonly XmlSerializer serializer = new XmlSerializer(
            typeof(Extended.CrossIndustryInvoice)
        );

        private static Extended.TradePrice Price(decimal amount, string typeCode = null) =>
            new Extended.TradePrice
            {
                TypeCode = typeCode,
                ChargeAmount = new Amount { Value = amount },
            };

        private static ReferencedDocumentEN16931 Reference(string id) =>
            new ReferencedDocumentEN16931 { IssuerAssignedID = new ID { Value = id } };

        [Test]
        public void Extended_110_NewFields_RoundTrip_ValidAgainstXsd()
        {
            var invoice =
                FacturxExporterTests.ExtendedInvoiceTests.GetInvoice_SpecificationModels();
            var line = invoice.SupplyChainTradeTransaction.IncludedSupplyChainTradeLineItem[0];
            var agreement = line.SpecifiedLineTradeAgreement;
            var netAmount = agreement.NetPriceProductTradePrice.ChargeAmount.Value;

            // Typed price first: the applied price must not depend on the position
            agreement.NetPriceProductTradePrices =
            [
                Price(999m, "AAA"),
                agreement.NetPriceProductTradePrice,
            ];
            agreement.GrossPriceProductTradePrices = [Price(998m, "AAA"), Price(20m)];
            agreement.EffectiveNetProductTradePrice = Price(15m);
            line.SpecifiedLineTradeSettlement.InvoiceReferencedDocument =
            [
                Reference("INV-1"),
                Reference("INV-2"),
            ];
            line.SpecifiedLineTradeSettlement.ApplicableTradeTax.GrandTotalAmount = new Amount
            {
                Value = 12m,
            };

            using var stream = new MemoryStream();
            serializer.Serialize(stream, invoice);

            stream.Position = 0;
            var errors = new List<string>();
            FacturxXsdValidator.ValidateXml(stream, FacturXConformanceLevelType.Extended, errors);
            Assert.That(errors, Is.Empty);

            stream.Position = 0;
            var result = (Extended.CrossIndustryInvoice)serializer.Deserialize(stream);
            var resultLine = result.SupplyChainTradeTransaction.IncludedSupplyChainTradeLineItem[0];
            var resultAgreement = resultLine.SpecifiedLineTradeAgreement;
            var resultSettlement = resultLine.SpecifiedLineTradeSettlement;

            Assert.That(resultAgreement.NetPriceProductTradePrices, Has.Length.EqualTo(2));
            Assert.That(resultAgreement.NetPriceProductTradePrices[0].TypeCode, Is.EqualTo("AAA"));
            Assert.That(
                resultAgreement.NetPriceProductTradePrice.ChargeAmount.Value,
                Is.EqualTo(netAmount)
            );
            Assert.That(resultAgreement.GrossPriceProductTradePrices, Has.Length.EqualTo(2));
            Assert.That(
                resultAgreement.GrossPriceProductTradePrice.ChargeAmount.Value,
                Is.EqualTo(20m)
            );
            Assert.That(
                resultAgreement.EffectiveNetProductTradePrice.ChargeAmount.Value,
                Is.EqualTo(15m)
            );
            Assert.That(
                resultSettlement.InvoiceReferencedDocument.Select(r => r.IssuerAssignedID.Value),
                Is.EqualTo(new[] { "INV-1", "INV-2" })
            );
            Assert.That(
                resultSettlement.ApplicableTradeTax.GrandTotalAmount.Value,
                Is.EqualTo(12m)
            );
        }

        [Test]
        public void NetPriceProductTradePrice_Set_KeepsTypedPrices()
        {
            var agreement = new Extended.LineTradeAgreement();
            Assert.That(agreement.NetPriceProductTradePrice, Is.Null);

            agreement.NetPriceProductTradePrices = [Price(999m, "AAA"), Price(10m)];
            agreement.NetPriceProductTradePrice = Price(11m);

            Assert.That(
                agreement.NetPriceProductTradePrices.Select(p => p.ChargeAmount.Value),
                Is.EquivalentTo(new[] { 11m, 999m })
            );

            agreement.NetPriceProductTradePrice = null;

            Assert.That(agreement.NetPriceProductTradePrice, Is.Null);
            Assert.That(agreement.NetPriceProductTradePrices, Has.Length.EqualTo(1));
        }
    }
}
