# Changelog

## 0.6.0-alpha-4

Update to Factur-X 1.10.0, applicable as of January 4, 2027.

### Breaking changes
- Extended profile: `LineTradeSettlement.InvoiceReferencedDocument` is now an array, as an invoice line can reference several preceding invoices.

  ```csharp
  // Before
  settlement.InvoiceReferencedDocument = reference;
  // After
  settlement.InvoiceReferencedDocument = [reference];
  ```

### Changed
- XSD, Schematron and code lists updated to 1.10.0 for all profiles. Among other changes, unit codes (`unitCode`) are now limited to 3 characters by the XSD.
- Extended profile: `LineTradeAgreement.NetPriceProductTradePrice` and `GrossPriceProductTradePrice` now return the price without a `TypeCode`, i.e. the price applied to the item. They return `null` if the line only has prices with a `TypeCode`.
- Extended profile: the new rule `BR-FXEXT-CO-32` may report warnings on invoices that had none with 1.09.2.

### Added
- Extended profile:
  - `LineTradeAgreement.NetPriceProductTradePrices` and `GrossPriceProductTradePrices`, to read and write up to 3 prices per line
  - `LineTradeAgreement.EffectiveNetProductTradePrice`
  - `TradePrice.TypeCode`
  - `TradeTaxExtended.GrandTotalAmount`
- Schematron: support for `if ... then ... else` expressions, and for sequences inside `for` / `let` bindings.

### Known limitations
- Extended profile: `GrandTotalAmount` is not available on the tax of line allowances and charges.
- Extended profile: in the 1.10.0 Schematron, the rules `BR-FXEXT-S-01`, `BR-FXEXT-E-01`, `BR-FXEXT-Z-01`, etc. no longer take the VAT category of logistics service charges into account. A valid invoice is therefore rejected if a VAT category of its VAT breakdown is only used by a logistics service charge.
