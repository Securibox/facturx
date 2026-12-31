using System.IO;
using System.Linq;
using System.Xml;
using NUnit.Framework;
using Securibox.FacturX.Schematron.Types;
using Securibox.FacturX.Schematron.Xslt;
using Assert = NUnit.Framework.Assert;

namespace Securibox.FacturX.Tests.SchematronTests
{
    /// <summary>
    /// A schematron 'report' is the opposite of an 'assert': it is raised when its test is true.
    /// Since Factur-X 1.10 all of them have flag="warning", which must not raise them on
    /// invoices that do not match the test.
    /// </summary>
    internal class ReportWarningTests
    {
        [TestCase(null, "true()", true)]
        [TestCase(null, "false()", false)]
        [TestCase("warning", "true()", true)]
        [TestCase("warning", "false()", false)]
        public void Report_IsRaisedOnlyWhenTestIsTrue(string? flag, string test, bool raised)
        {
            var document = new XmlDocument();
            document.LoadXml("<root/>");
            var report = new Report
            {
                Test = test,
                Flag = flag!,
                DescriptionFragment = "message",
            };

            var result = report.Evaluate(
                new Schema(),
                document.CreateNavigator()!,
                new SchematronContext(new NameTable(), new Let[0])
            );

            Assert.That(result.IsWarning, Is.EqualTo(raised));
            Assert.That(result.IsError, Is.False);
        }

        [TestCase("Minimum", "MINIMUM")]
        [TestCase("BasicWL", "BASIC_WL")]
        [TestCase("Basic", "BASIC")]
        [TestCase("EN16931", "EN_16931")]
        [TestCase("Extended", "EXTENDED")]
        public void ValidInvoice_IsValidWithoutWarnings(string folder, string suffix)
        {
            using var importer = new FacturxImporter(
                Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "Invoices",
                    folder,
                    $"Facture_F20260023-LE_FOURNISSEUR-POUR-LE_CLIENT_{suffix}.pdf"
                )
            );

            var isValid = importer.IsFacturXValid();

            Assert.That(importer.validationReport.Select(r => r.Description), Is.Empty);
            Assert.That(isValid, Is.True);
        }
    }
}
