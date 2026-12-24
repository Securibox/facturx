using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Securibox.FacturX.Models.Enums;

namespace Securibox.FacturX.Tests.SchematronTests
{
    /// <summary>
    /// Pass/fail checks for the Extended rules introduced in 1.10 that rely on 'if ... then ...
    /// else' and on sequences inside 'for' bindings, which go through custom handling in
    /// Schematron.Types.Assert. The XML is a minimal invoice, so only the targeted rule is
    /// asserted, not the overall validation result.
    /// </summary>
    internal class ExtendedConditionalRulesTests
    {
        private static string BuildInvoice(
            string currency = "EUR",
            string netPrices = "<ram:NetPriceProductTradePrice><ram:ChargeAmount>10.00</ram:ChargeAmount></ram:NetPriceProductTradePrice>",
            string lineTotal = "20.00",
            string vatAmount = "4.00"
        ) =>
            $"""
                <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:udt="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
                  <rsm:SupplyChainTradeTransaction>
                    <ram:IncludedSupplyChainTradeLineItem>
                      <ram:SpecifiedLineTradeAgreement>{netPrices}</ram:SpecifiedLineTradeAgreement>
                      <ram:SpecifiedLineTradeDelivery>
                        <ram:BilledQuantity unitCode="C62">2</ram:BilledQuantity>
                      </ram:SpecifiedLineTradeDelivery>
                      <ram:SpecifiedLineTradeSettlement>
                        <ram:ApplicableTradeTax>
                          <ram:TypeCode>VAT</ram:TypeCode>
                          <ram:CategoryCode>S</ram:CategoryCode>
                          <ram:RateApplicablePercent>20.00</ram:RateApplicablePercent>
                        </ram:ApplicableTradeTax>
                        <ram:SpecifiedTradeSettlementLineMonetarySummation>
                          <ram:LineTotalAmount>{lineTotal}</ram:LineTotalAmount>
                        </ram:SpecifiedTradeSettlementLineMonetarySummation>
                      </ram:SpecifiedLineTradeSettlement>
                    </ram:IncludedSupplyChainTradeLineItem>
                    <ram:ApplicableHeaderTradeSettlement>
                      <ram:InvoiceCurrencyCode>{currency}</ram:InvoiceCurrencyCode>
                      <ram:ApplicableTradeTax>
                        <ram:CalculatedAmount>{vatAmount}</ram:CalculatedAmount>
                        <ram:TypeCode>VAT</ram:TypeCode>
                        <ram:BasisAmount>20.00</ram:BasisAmount>
                        <ram:CategoryCode>S</ram:CategoryCode>
                        <ram:RateApplicablePercent>20.00</ram:RateApplicablePercent>
                      </ram:ApplicableTradeTax>
                    </ram:ApplicableHeaderTradeSettlement>
                  </rsm:SupplyChainTradeTransaction>
                </rsm:CrossIndustryInvoice>
                """;

        private static string[] FailedRules(string xml)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
            var result = FacturxSchematronValidator.ValidateXml(
                stream,
                FacturXConformanceLevelType.Extended
            );

            return result
                ._results.Where(r => r.IsError || r.IsWarning)
                .Select(r => r.BusinessRuleCode!)
                .Distinct()
                .ToArray();
        }

        #region BR-FXEXT-CO-32 (if ... then ... else for ... return if ...)

        // The tolerance is 2 minor currency units: 0.02 for EUR, 2 for JPY
        [TestCase("EUR", "20.00", false)]
        [TestCase("EUR", "20.02", false)]
        [TestCase("EUR", "20.03", true)]
        [TestCase("JPY", "22.00", false)]
        [TestCase("JPY", "23.00", true)]
        public void BR_FXEXT_CO_32_LineTotal(string currency, string lineTotal, bool fails)
        {
            var failed = FailedRules(BuildInvoice(currency: currency, lineTotal: lineTotal));

            Assert.That(failed.Contains("BR-FXEXT-CO-32"), Is.EqualTo(fails));
        }

        [Test]
        public void BR_FXEXT_CO_32_TypedPriceIsIgnored_SUCCESS()
        {
            var prices =
                "<ram:NetPriceProductTradePrice><ram:TypeCode>AAA</ram:TypeCode><ram:ChargeAmount>999.00</ram:ChargeAmount></ram:NetPriceProductTradePrice>"
                + "<ram:NetPriceProductTradePrice><ram:ChargeAmount>10.00</ram:ChargeAmount></ram:NetPriceProductTradePrice>";

            var failed = FailedRules(BuildInvoice(netPrices: prices));

            Assert.That(failed, Does.Not.Contain("BR-FXEXT-CO-32"));
        }

        [Test]
        public void BR_FXEXT_CO_32_NoPrice_SUCCESS()
        {
            var failed = FailedRules(BuildInvoice(netPrices: ""));

            Assert.That(failed, Does.Not.Contain("BR-FXEXT-CO-32"));
        }

        [Test]
        public void BR_FXEXT_CO_32_ZeroBasisQuantity_FAILS()
        {
            var price =
                "<ram:NetPriceProductTradePrice><ram:ChargeAmount>10.00</ram:ChargeAmount><ram:BasisQuantity>0</ram:BasisQuantity></ram:NetPriceProductTradePrice>";

            var failed = FailedRules(BuildInvoice(netPrices: price));

            Assert.That(failed, Does.Contain("BR-FXEXT-CO-32"));
        }

        #endregion

        #region BR-FXEXT-S-09b (sequence of currency codes inside a 'for' binding)

        // One line: the tolerance is 1 minor currency unit, 0.01 for EUR and 1 for JPY
        [TestCase("EUR", "4.00", false)]
        [TestCase("EUR", "4.01", false)]
        [TestCase("EUR", "4.02", true)]
        [TestCase("JPY", "5.00", false)]
        [TestCase("JPY", "6.00", true)]
        public void BR_FXEXT_S_09b_VatAmount(string currency, string vatAmount, bool fails)
        {
            var failed = FailedRules(BuildInvoice(currency: currency, vatAmount: vatAmount));

            Assert.That(failed.Contains("BR-FXEXT-S-09b"), Is.EqualTo(fails));
        }

        #endregion
    }
}
