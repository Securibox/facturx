using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using NUnit.Framework;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Securibox.FacturX.Models.Enums;

namespace Securibox.FacturX.Tests.SchematronTests
{
    /// <summary>
    /// Takes a valid invoice of each profile, breaks a single thing in its XML and checks that the
    /// validation reports it. The goal is to test that failures are reported for every profile, not
    /// to test each official rule.
    /// </summary>
    internal class InvalidInvoiceTests
    {
        private const string DocumentId =
            "//*[local-name()='ExchangedDocument']/*[local-name()='ID']";
        private const string Currency = "//*[local-name()='InvoiceCurrencyCode']";
        private const string BilledQuantity = "//*[local-name()='BilledQuantity']";

        private static string GetPdfPath(string profile)
        {
            var suffix = profile switch
            {
                "BasicWL" => "BASIC_WL",
                "EN16931" => "EN_16931",
                _ => profile.ToUpperInvariant(),
            };

            return Path.Combine(
                Directory.GetCurrentDirectory(),
                "Invoices",
                profile,
                $"Facture_F20260023-LE_FOURNISSEUR-POUR-LE_CLIENT_{suffix}.pdf"
            );
        }

        private static FacturXConformanceLevelType GetLevel(string profile) =>
            profile switch
            {
                "Minimum" => FacturXConformanceLevelType.Minimum,
                "BasicWL" => FacturXConformanceLevelType.BasicWL,
                "Basic" => FacturXConformanceLevelType.Basic,
                "EN16931" => FacturXConformanceLevelType.EN16931,
                _ => FacturXConformanceLevelType.Extended,
            };

        // Reads the XML as is, so that the tests do not depend on the serialization of the models
        private static XmlDocument LoadInvoice(string profile)
        {
            using var pdf = PdfReader.Open(GetPdfPath(profile), PdfDocumentOpenMode.Import);
            // The PDF can also contain attachments
            var invoiceXml = pdf
                .Internals.GetAllObjects()
                .OfType<PdfDictionary>()
                .Where(d => d.Elements.GetName("/Type") == "/EmbeddedFile")
                .Where(d => d.Stream?.TryUncompress() == true)
                .Select(d => d.Stream!.Value)
                .Single(bytes => Encoding.UTF8.GetString(bytes).Contains(":CrossIndustryInvoice"));

            using var stream = new MemoryStream(invoiceXml);
            var document = new XmlDocument();
            document.Load(stream);
            return document;
        }

        private static XmlElement Select(XmlDocument document, string xpath)
        {
            var element = document.SelectSingleNode(xpath) as XmlElement;
            Assert.That(element, Is.Not.Null, $"{xpath} not found in the source invoice");
            return element!;
        }

        private static MemoryStream ToStream(XmlDocument document)
        {
            var stream = new MemoryStream();
            document.Save(stream);
            stream.Position = 0;
            return stream;
        }

        private static (bool IsValid, string[] Errors, string[] Warnings) ValidateSchematron(
            XmlDocument document,
            string profile
        )
        {
            using var stream = ToStream(document);
            var result = FacturxSchematronValidator.ValidateXml(stream, GetLevel(profile));

            return (
                result._isSuccessfullValidation,
                result._results.Where(r => r.IsError).Select(r => r.BusinessRuleCode!).ToArray(),
                result._results.Where(r => r.IsWarning).Select(r => r.BusinessRuleCode!).ToArray()
            );
        }

        private static List<string> ValidateXsd(XmlDocument document, string profile)
        {
            using var stream = ToStream(document);
            var errors = new List<string>();
            var isValid = FacturxXsdValidator.ValidateXml(stream, GetLevel(profile), errors);

            Assert.That(isValid, Is.EqualTo(errors.Count == 0));
            return errors;
        }

        [TestCase("Minimum")]
        [TestCase("BasicWL")]
        [TestCase("Basic")]
        [TestCase("EN16931")]
        [TestCase("Extended")]
        public void MissingInvoiceNumber_IsFacturXValid_ReturnsFalse(string profile)
        {
            var document = LoadInvoice(profile);
            Select(document, DocumentId).InnerText = string.Empty;

            using var pdf = File.OpenRead(GetPdfPath(profile));
            using var xml = ToStream(document);
            using var facturX = new FacturxExporter().CreateFacturXStream(
                pdf,
                xml,
                GetLevel(profile),
                failOnError: false
            );
            using var importer = new FacturxImporter(facturX);

            Assert.That(importer.IsFacturXValid(), Is.False);
            Assert.That(
                importer.validationReport.Where(r => r.IsError).Select(r => r.BusinessRuleCode),
                Does.Contain("BR-02")
            );
        }

        // The allowed currencies come from the code lists (codedb), through document(...)
        [TestCase("Minimum", "FX-SCH-A-000040")]
        [TestCase("BasicWL", "FX-SCH-A-000464")]
        [TestCase("Basic", "FX-SCH-A-000514")]
        [TestCase("EN16931", "FX-SCH-A-000595")]
        [TestCase("Extended", "FX-SCH-A-000861")]
        public void UnknownCurrency_ReportsError(string profile, string rule)
        {
            var document = LoadInvoice(profile);
            Assert.That(ValidateSchematron(document, profile).Errors, Is.Empty);

            Select(document, Currency).InnerText = "XXY";
            var result = ValidateSchematron(document, profile);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Does.Contain(rule));
        }

        // 'report' rule: raised because the attribute is present
        [TestCase("Minimum")]
        [TestCase("BasicWL")]
        [TestCase("Basic")]
        [TestCase("EN16931")]
        [TestCase("Extended")]
        public void UnusedAttribute_ReportsOnlyThatWarning(string profile)
        {
            var document = LoadInvoice(profile);
            Select(document, DocumentId).SetAttribute("schemeID", "0002");

            var result = ValidateSchematron(document, profile);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EqualTo(new[] { "FX-SCH-R-001520" }));
        }

        // Minimum and BasicWL have no invoice lines
        [TestCase("Basic")]
        [TestCase("EN16931")]
        [TestCase("Extended")]
        public void UnitCodeLongerThan3Characters_ReportsXsdError(string profile)
        {
            var document = LoadInvoice(profile);
            Assert.That(ValidateXsd(document, profile), Is.Empty);

            Select(document, BilledQuantity).SetAttribute("unitCode", "ABCD");
            var errors = ValidateXsd(document, profile);

            Assert.That(errors, Is.Not.Empty);
            Assert.That(errors, Has.All.Contain("unitCode"));
        }

        [TestCase("Minimum")]
        [TestCase("BasicWL")]
        [TestCase("Basic")]
        [TestCase("EN16931")]
        [TestCase("Extended")]
        public void UnknownElement_ReportsXsdError(string profile)
        {
            var document = LoadInvoice(profile);
            Assert.That(ValidateXsd(document, profile), Is.Empty);

            var id = Select(document, DocumentId);
            id.ParentNode!.AppendChild(document.CreateElement("ram", "Unknown", id.NamespaceURI));

            Assert.That(ValidateXsd(document, profile), Has.Some.Contain("Unknown"));
        }
    }
}
