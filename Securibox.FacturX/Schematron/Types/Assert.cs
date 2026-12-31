using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;
using System.Xml.XPath;
using System.Xml.Xsl;
using Securibox.FacturX.Schematron.Xslt;
using Wmhelp.XPath2;
#if NET462
using Securibox.FacturX.Compatibility;
#endif

namespace Securibox.FacturX.Schematron.Types
{
    /*
     * assert = element assert {
     *   attribute test { exprValue },
     *   attribute flag { flagValue }?,
     *   attribute id { xsd:ID }?,
     *   attribute diagnostics { xsd:IDREFS }?,
     *   attribute properties { xsd:IDREFS }?,
     *   rich,
     *   linkable,
     *   (foreign & (text | name | value-of | emph | dir | span)*)
     *   }
     */
    [Serializable]
    public class Assert : IXmlSerializable
    {
        public string Id { get; set; }

        public string Test { get; set; }

        public string Flag { get; set; }

        public string Diagnostics { get; set; }

        public string Properties { get; set; }

        #region Linkable
        public string Role { get; set; }

        public string Subject { get; set; }
        #endregion

        #region Rich Attributes
        public string Icon { get; set; }

        public string See { get; set; }

        public string Fpi { get; set; }
        #endregion

        public string DescriptionFragment { get; set; }

        public string EvaluateDescriptionFragment(XsltContext context)
        {
            var fragment = new XmlDocument();
            var nav = fragment.CreateNavigator();
            if (nav != null)
            {
                fragment.LoadXml(
                    $"<root xmlns:sch=\"http://purl.oclc.org/dsdl/schematron\">{this.DescriptionFragment}</root>"
                );
                var nsMgr = new XmlNamespaceManager(fragment.NameTable);
                nsMgr.AddNamespace("sch", "http://purl.oclc.org/dsdl/schematron");
                var nodes = fragment.SelectNodes("//sch:value-of", nsMgr);
                if (nodes != null && nodes.Count > 0)
                {
                    foreach (XmlNode node in nodes)
                    {
                        if (node.Attributes != null && node.Attributes["select"].Value != null)
                        {
                            var evalExpr = XPathExpression.Compile(node.Attributes["select"].Value);
                            evalExpr.SetContext(context);
                            var text = nav.Evaluate(evalExpr);
                            var replNode = fragment.CreateTextNode((string)text);
                            if (node.ParentNode != null)
                            {
                                node.ParentNode.ReplaceChild(replNode, node);
                            }
                        }
                    }
                }
            }

            var result = fragment.DocumentElement?.InnerXml.Trim().Split('\n');
            if (result != null && result.Length > 0)
            {
#if NET462
                return CompatibilityExtensions.JoinChar('\n', result.Select(x => x.Trim()));
#else
                return String.Join('\n', result.Select(x => x.Trim()));
#endif
            }
            else
            {
                return string.Empty;
            }
        }

        public virtual EvaluationResult Evaluate(
            Schema schema,
            XPathNavigator navigator,
            XsltContext context
        )
        {
            var assert = this
                .Test.Replace("\r\n", " ")
                .Replace('\n', ' ')
                .Replace('\r', ' ')
                .Trim();

            assert = Regex.Replace(assert, @"\s+", " ");
            var result = EvaluateLogicalExpression(context, navigator, assert);
            var failed = !result;
            var isWarningFlag = string.Equals(
                this.Flag,
                "warning",
                StringComparison.OrdinalIgnoreCase
            );

            return new EvaluationResult
            {
                Assertion = this,
                IsError = failed && !isWarningFlag,
                IsWarning = failed && isWarningFlag,
                AssertInnerText = this.EvaluateDescriptionFragment(context),
            };
        }

        public bool EvaluateLogicalExpression(
            XsltContext context,
            XPathNavigator navigator,
            string expr
        )
        {
            expr = TrimOuterParentheses(expr);

            // The 'else' branch extends to the end of the expression, so a leading 'if' has to be
            // handled before splitting on 'or' / 'and'
            if (TrySplitConditional(expr, out var condition, out var thenExpr, out var elseExpr))
            {
                return EvaluateLogicalExpression(context, navigator, condition)
                    ? EvaluateLogicalExpression(context, navigator, thenExpr)
                    : EvaluateLogicalExpression(context, navigator, elseExpr);
            }

            var orParts = SplitTopLevel(expr, " or ");
            if (orParts.Length > 1)
            {
                return orParts.Any(part => EvaluateLogicalExpression(context, navigator, part));
            }

            var andParts = SplitTopLevel(expr, " and ");
            if (andParts.Length > 1)
            {
                return andParts.All(part => EvaluateLogicalExpression(context, navigator, part));
            }

            var pattern0 = "document\\(.*\\)(\\/.*)";
            var pattern1 = "document\\(.*,.*\\)";
            if (new Regex(pattern0).IsMatch(expr) || new Regex(pattern1).IsMatch(expr))
            {
                return EvaluateDocumentFunction(navigator, context, expr);
            }
            else
            {
                return GetAndEvaluateResult(context, navigator, expr);
            }
        }

        private bool EvaluateDocumentFunction(
            XPathNavigator navigator,
            XsltContext context,
            string exp
        )
        {
            exp = exp.Replace(")", ",\'") + "\')";
            var compiledExpr = navigator.Compile(exp);
            compiledExpr.SetContext(context);

            var result = navigator.Evaluate(compiledExpr);
            var returnType = compiledExpr.ReturnType;

            var ok = returnType switch
            {
                XPathResultType.Boolean => (bool)result,
                XPathResultType.Error => false,
                XPathResultType.NodeSet => ((XPathNodeIterator)result).Count != 0,
                XPathResultType.Number => int.TryParse(result.ToString(), out int t),
                XPathResultType.String => !String.IsNullOrEmpty((string)result),
                _ => false,
            };

            return ok;
        }

        private bool GetAndEvaluateResult(
            XsltContext context,
            XPathNavigator navigator,
            string expr,
            Dictionary<string, Object>? variablesDictionary = null
        )
        {
            #region Every condition
            var everyMatch = Regex.Match(
                expr,
                @"every\s+(.*)\s+satisfies\s+(.+)",
                RegexOptions.Singleline
            );
            if (everyMatch.Success && expr.Contains(" let "))
            {
                var parts = everyMatch
                    .Groups[1]
                    .ToString()
                    .Split([" in "], StringSplitOptions.None);
                var varName = parts[0].TrimStart('$').Trim();
                var exprPart = parts[1].Trim();
                var resultExprPart = navigator.XPath2Evaluate(exprPart, context);
                var varValues = new List<object>();
                if (resultExprPart is XPath2NodeIterator iterator)
                {
                    while (iterator.MoveNext())
                    {
                        varValues.Add(iterator.Current.TypedValue ?? iterator.Current.Value);
                    }
                }
                else if (resultExprPart is IEnumerable<object> sequence)
                {
                    foreach (var item in sequence)
                    {
                        varValues.Add(item);
                    }
                }
                else
                {
                    varValues.Add(resultExprPart);
                }

                var condition = everyMatch.Groups[2].ToString().Trim();
#if NET462
                if (condition.StartsWithChar('(') && condition.EndsWithChar(')'))
#else
                if (condition.StartsWith('(') && condition.EndsWith(')'))
#endif
                {
                    condition = condition.Substring(1, condition.Length - 2);
                }

                if (variablesDictionary is null)
                {
                    variablesDictionary = new Dictionary<string, object>();
                }

                foreach (var value in varValues)
                {
                    variablesDictionary[varName] = value;
                    if (!GetAndEvaluateResult(context, navigator, condition, variablesDictionary))
                    {
                        return false;
                    }
                }

                return true;
            }
            #endregion

            #region Some condition
            var someMatch = Regex.Match(
                expr,
                @"some\s+(.*)\s+satisfies\s+(.+)",
                RegexOptions.Singleline
            );

            if (someMatch.Success && expr.Contains(" let "))
            {
                var parts = someMatch.Groups[1].ToString().Split([" in "], StringSplitOptions.None);

                var varName = parts[0].TrimStart('$').Trim();
                var exprPart = Regex.Replace(parts[1].Trim(), @"xs:decimal\s*\(([^)]+)\)", "$1");
                var nodes = navigator.Select(exprPart, context);
                var varValues = new List<object>();
                while (nodes.MoveNext())
                {
                    varValues.Add(nodes.Current.UnderlyingObject ?? nodes.Current.Value);
                }

                if (variablesDictionary is null)
                {
                    variablesDictionary = new Dictionary<string, object>();
                }

                string condition = someMatch.Groups[2].ToString().Trim();
#if NET462
                if (condition.StartsWithChar('(') && condition.EndsWithChar(')'))
#else
                if (condition.StartsWith('(') && condition.EndsWith(')'))
#endif
                {
                    condition = condition.Substring(1, condition.Length - 2);
                }

                foreach (var value in varValues)
                {
                    variablesDictionary[varName] = value;
                    if (GetAndEvaluateResult(context, navigator, condition, variablesDictionary))
                    {
                        return true;
                    }
                }

                return false;
            }
            #endregion

            // Anchored: a nested 'for' (e.g. inside sum(...)) is left to XPath2
            var match = Regex.Match(
                expr,
                @"^(?:for|let)\s+(.*?)\s+return\s+(.+)",
                RegexOptions.Singleline
            );

            var schematronContext = context as SchematronContext;
            if (schematronContext == null)
            {
                throw new Exception("Schematron context is null");
            }

            object result;
            if (match.Success)
            {
                result = EvaluateForOrLetExpression(
                    context,
                    navigator,
                    match,
                    schematronContext,
                    variablesDictionary
                );

                return ConvertResultToBoolean(result);
            }

            var variables = new Dictionary<XmlQualifiedName, object>();
            foreach (var let in schematronContext.Lets)
            {
                if (let.Value == ".")
                {
                    variables[new XmlQualifiedName(let.Name)] = navigator.Value;
                }
                else
                {
                    variables[new XmlQualifiedName(let.Name)] = let.Value;
                }
            }

            var compiledExpr = XPath2Expression.Compile(expr, context);
            var returnType = compiledExpr.GetResultType(variables);
            if (variables.Count != 0)
            {
                result = navigator.XPath2Evaluate(
                    expr,
                    context,
                    DynamicXPathVariables.BuildDynamicProps(variables)
                );
            }
            else
            {
                result = navigator.XPath2Evaluate(expr, context);
            }

            return ConvertResultToBoolean(result);
        }

        private object EvaluateForOrLetExpression(
            XsltContext context,
            XPathNavigator navigator,
            Match forMatch,
            SchematronContext schematronContext,
            Dictionary<string, Object>? existingVariables = null
        )
        {
            var bindings = forMatch.Groups[1].Value.Trim();
            var returnExpr = forMatch.Groups[2].Value.Trim();

            var bindingParts = SplitBindings(bindings)
                .Select(b => b.Trim())
#if NET462
                .Where(b => b.StartsWithChar('$'))
#else
                .Where(b => b.StartsWith('$'))
#endif
                .ToArray();

            var variables = new Dictionary<XmlQualifiedName, object>();
            foreach (var let in schematronContext.Lets)
            {
                if (let.Value == ".")
                {
                    variables[new XmlQualifiedName(let.Name)] = navigator.Value;
                }
                else
                {
                    variables[new XmlQualifiedName(let.Name)] = let.Value;
                }
            }

            if (existingVariables != null)
            {
                foreach (var kvp in existingVariables)
                {
                    variables[new XmlQualifiedName(kvp.Key)] = kvp.Value;
                }
            }

            foreach (var binding in bindingParts)
            {
                if (binding.Contains(" in "))
                {
                    var parts = binding.Split([" in "], StringSplitOptions.None);
                    if (parts.Length != 2)
                        throw new ArgumentException($"Invalid binding: {binding}");

                    var varName = parts[0].TrimStart('$').Trim();
                    var exprPart = parts[1].Trim();
                    var value = navigator.XPath2Evaluate(
                        exprPart,
                        context,
                        variables.Count > 0
                            ? DynamicXPathVariables.BuildDynamicProps(variables)
                            : null
                    );

                    if (value == null || value.ToString() == "()")
                    {
                        value = 0;
                    }

                    variables[new XmlQualifiedName(varName)] = value;
                }
                else if (binding.Contains(":="))
                {
                    var parts = binding.Split([":="], StringSplitOptions.None);
                    if (parts.Length != 2)
                        throw new ArgumentException($"Invalid 'let' binding: {binding}");

                    var varName = parts[0].TrimStart('$').Trim();
                    var exprPart = parts[1].Trim();

                    var value = navigator.XPath2Evaluate(
                        exprPart,
                        context,
                        variables.Count > 0
                            ? DynamicXPathVariables.BuildDynamicProps(variables)
                            : null
                    );

                    if (value == null || value.ToString() == "()")
                    {
                        value = 0;
                    }

                    variables[new XmlQualifiedName(varName)] = value;
                }
                else
                {
                    throw new ArgumentException($"Invalid binding: {binding}");
                }
            }

            return navigator.XPath2Evaluate(
                returnExpr,
                context,
                variables.Count > 0 ? DynamicXPathVariables.BuildDynamicProps(variables) : null
            );
        }

        private bool ConvertResultToBoolean(object result)
        {
            if (result == null)
                return false;

            switch (result)
            {
                case bool b:
                    return b;
                case XPath2NodeIterator iterator:
                    return iterator.Count != 0;
                case int i:
                    return i != 0;
                case long l:
                    return l != 0;
                case double d:
                    return !double.IsNaN(d) && d != 0;
                case decimal dec:
                    return dec != 0;
                case float f:
                    return !float.IsNaN(f) && f != 0;
                case string str:
                    return !string.IsNullOrEmpty(str);
                default:
                    if (int.TryParse(result.ToString(), out int parsed))
                    {
                        return parsed != 0;
                    }
                    return true;
            }
        }

        private string[] SplitTopLevel(string expr, string op)
        {
            var parts = new List<string>();
            int parenDepth = 0;
            int bracketsDepth = 0;
            int last = 0;
            int i = 0;

            while (i <= expr.Length - op.Length)
            {
                if (
                    char.IsLetter(expr[i])
                    && (
                        expr.Substring(i).StartsWith("for", StringComparison.OrdinalIgnoreCase)
                        || expr.Substring(i).StartsWith("let", StringComparison.OrdinalIgnoreCase)
                    )
                )
                {
                    var match = Regex.Match(
                        expr,
                        @"(?:for|let)\s+(.*?)\s+return\s+(.+)",
                        RegexOptions.Singleline
                    );
                    if (match.Success)
                    {
                        int forBlockLength = match.Length;
                        i += forBlockLength;
                        continue;
                    }
                }

                if (expr[i] == '(')
                {
                    parenDepth++;
                }
                else if (expr[i] == ')')
                {
                    parenDepth--;
                }
                else if (expr[i] == '[')
                {
                    bracketsDepth++;
                }
                else if (expr[i] == ']')
                {
                    bracketsDepth--;
                }

                if (parenDepth == 0 && bracketsDepth == 0 && expr.Substring(i, op.Length) == op)
                {
                    parts.Add(expr.Substring(last, i - last).Trim());
                    last = i + op.Length;
                    i += op.Length - 1;
                }

                i++;
            }

            if (last < expr.Length)
            {
                parts.Add(expr.Substring(last).Trim());
            }

            return parts.ToArray();
        }

        /// <summary>
        /// Returns the positions that are outside any parentheses, brackets and string literals.
        /// </summary>
        private static IEnumerable<int> GetTopLevelPositions(string expr)
        {
            int depth = 0;
            char? quote = null;

            for (int i = 0; i < expr.Length; i++)
            {
                var c = expr[i];
                if (quote != null)
                {
                    if (c == quote)
                    {
                        quote = null;
                    }
                }
                else if (c is '\'' or '"')
                {
                    quote = c;
                }
                else if (c is '(' or '[')
                {
                    depth++;
                }
                else if (c is ')' or ']')
                {
                    depth--;
                }
                else if (depth == 0)
                {
                    yield return i;
                }
            }
        }

        /// <summary>
        /// Splits 'for' / 'let' bindings on the commas that separate them, ignoring the ones that
        /// belong to a function call, a sequence, a predicate or a string literal.
        /// </summary>
        private static List<string> SplitBindings(string bindings)
        {
            var parts = new List<string>();
            int last = 0;

            foreach (var i in GetTopLevelPositions(bindings))
            {
                if (bindings[i] == ',')
                {
                    parts.Add(bindings.Substring(last, i - last));
                    last = i + 1;
                }
            }

            parts.Add(bindings.Substring(last));
            return parts;
        }

        /// <summary>
        /// Splits an expression of the form 'if (condition) then a else b'.
        /// </summary>
        private static bool TrySplitConditional(
            string expr,
            out string condition,
            out string thenExpr,
            out string elseExpr
        )
        {
            condition = thenExpr = elseExpr = string.Empty;

            if (!Regex.IsMatch(expr, @"^if\s*\("))
            {
                return false;
            }

            int thenIndex = -1;
            int nestedConditionals = 0;
            var keyword = new Regex(@"\G(?<![\w:$.\-/@])(if(?=\s*\()|then|else)(?![\w:.\-])");

            foreach (var i in GetTopLevelPositions(expr).Skip(1))
            {
                var match = keyword.Match(expr, i);
                if (!match.Success)
                {
                    continue;
                }

                if (match.Value == "if")
                {
                    nestedConditionals++;
                }
                else if (match.Value == "then" && thenIndex < 0)
                {
                    thenIndex = i;
                }
                else if (match.Value == "else" && nestedConditionals > 0)
                {
                    nestedConditionals--;
                }
                else if (match.Value == "else" && thenIndex >= 0)
                {
                    condition = expr.Substring(2, thenIndex - 2).Trim();
                    thenExpr = expr.Substring(thenIndex + 4, i - thenIndex - 4).Trim();
                    elseExpr = expr.Substring(i + 4).Trim();
                    return true;
                }
            }

            return false;
        }

        private static string TrimOuterParentheses(string expr)
        {
            expr = expr.Trim();
#if NET462
            while (expr.StartsWithChar('(') && expr.EndsWithChar(')'))
#else
            while (expr.StartsWith('(') && expr.EndsWith(')'))
#endif
            {
                int depth = 0;
                bool matched = false;

                for (int i = 0; i < expr.Length; i++)
                {
                    if (expr[i] == '(')
                    {
                        depth++;
                    }
                    else if (expr[i] == ')')
                    {
                        depth--;
                    }
                    if (depth == 0 && i < expr.Length - 1)
                    {
                        matched = false;
                        break;
                    }

                    matched = depth == 0 && i == expr.Length - 1;
                }

                if (matched)
                {
                    expr = expr.Substring(1, expr.Length - 2).Trim();
                }
                else
                {
                    break;
                }
            }

            return expr;
        }

        public XmlSchema GetSchema()
        {
            throw new NotImplementedException();
        }

        public void ReadXml(XmlReader reader)
        {
            this.Id = reader.GetAttribute("id");
            this.Test = reader.GetAttribute("test");
            this.Flag = reader.GetAttribute("flag");
            this.Role = reader.GetAttribute("role");
            this.Subject = reader.GetAttribute("subject");
            this.Icon = reader.GetAttribute("icon");
            this.See = reader.GetAttribute("see");
            this.Fpi = reader.GetAttribute("fpi");
            this.DescriptionFragment = reader.ReadInnerXml();
            reader.Read();
        }

        public void WriteXml(XmlWriter writer)
        {
            throw new NotImplementedException();
        }
    }
}
