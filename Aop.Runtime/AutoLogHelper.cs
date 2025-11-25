using DynamicExpresso;
using System.Linq.Expressions;
using System.Text;
using System.Text.RegularExpressions;

namespace Aop.Runtime
{
    /// <summary>
    /// Provides static utilities for template variable detection and compilation.
    /// Used by IL weaver at compile-time and by AutoLogContext at runtime.
    /// </summary>
    public static class AutoLogHelper
    {
        private enum TemplateState { Literal, InExpression }

        /// <summary>
        /// Extracts expression locations and variables from template using state machine.
        /// Handles {{ and }} escaping, validates expressions with DynamicExpresso.
        /// </summary>
        /// <param name="template">Template string with {expression} patterns</param>
        /// <returns>Tuple of (expression locations, unique variables)</returns>
        public static ((int pos, int len)[] ExpressionLocations, string[] Variables) ExtractExpressionLocations(string template)
        {
            if (string.IsNullOrEmpty(template))
                return (Array.Empty<(int, int)>(), Array.Empty<string>());

            var expressionLocations = new List<(int pos, int len)>();
            var variables = new HashSet<string>();

            var interpreter = new Interpreter();

            var state = TemplateState.Literal;
            int exprStart = -1;

            for (int i = 0; i < template.Length; i++)
            {
                char c = template[i];

                if (state == TemplateState.Literal)
                {
                    if (c == '{')
                    {
                        if (i + 1 < template.Length && template[i + 1] == '{')
                        {
                            i++; // skip escaped {
                        }
                        else
                        {
                            exprStart = i + 1;
                            state = TemplateState.InExpression;
                        }
                    }
                    else if (c == '}')
                    {
                        if (i + 1 < template.Length && template[i + 1] == '}')
                        {
                            i++; // skip escaped }
                        }
                    }
                }
                else // InExpression
                {
                    if (c == '}')
                    {
                        var expr = template[exprStart..i].Trim();

                        if (TryParseExpression(expr, interpreter, out var exprVariables))
                        {
                            expressionLocations.Add((exprStart - 1, i - exprStart + 2)); // include closing brace

                            foreach (var v in exprVariables) variables.Add(v);

                            exprStart = -1;
                            state = TemplateState.Literal;
                        }
                    }
                }
            }

            return (expressionLocations.ToArray(), variables.ToArray());
        }

        /// <summary>
        /// Attempts to parse expression and extract variables.
        /// </summary>
        private static bool TryParseExpression(string expression, Interpreter interpreter, out List<string> variables)
        {
            variables = new List<string>();

            if (string.IsNullOrWhiteSpace(expression))
                return false;

            try
            {
                var identifiers = interpreter.DetectIdentifiers(expression);

                foreach (var identifier in identifiers.UnknownIdentifiers)
                {
                    variables.Add(identifier);
                }

                return true;
            }
            catch
            {
                // Fallback: try simple regex extraction
                try
                {
                    var identifierRegex = new Regex(@"\b([a-zA-Z_][a-zA-Z0-9_]*)\b");
                    var matches = identifierRegex.Matches(expression);

                    bool foundAny = false;
                    foreach (Match match in matches)
                    {
                        var identifier = match.Groups[1].Value;
                        if (!IsKeyword(identifier))
                        {
                            variables.Add(identifier);
                            foundAny = true;
                        }
                    }

                    return foundAny;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Compiles a template string into a single fully-compiled delegate.
        /// Directly inlines DynamicExpresso expression trees into StringBuilder expression.
        /// </summary>
        /// <param name="template">Template string with {expression} patterns</param>
        /// <param name="variableTypes">Dictionary of variable names to their types</param>
        /// <returns>Function that accepts a dictionary and returns formatted string</returns>
        public static Func<Dictionary<string, object>, string> CompileTemplate(string template, IList<(int pos, int len)> expressionLocations, Dictionary<string, Type> variableTypes)
        {
            if (string.IsNullOrEmpty(template))
                return _ => string.Empty;

            // Create interpreter and reference common types
            var interpreter = new Interpreter(InterpreterOptions.DefaultCaseInsensitive);
            interpreter.Reference(typeof(DateTime));
            interpreter.Reference(typeof(Math));
            interpreter.Reference(typeof(Guid));
            interpreter.Reference(typeof(string));

            // Create parameter definitions with types for compilation
            var parameterNames = variableTypes.Keys.ToArray();
            var parameterDefs = variableTypes.Select(kvp =>
                new Parameter(kvp.Key, kvp.Value)).ToArray();

            // Parse each {expression} using DynamicExpresso
            var compiledLambdas = new List<Lambda>();

            foreach (var (pos,len) in expressionLocations)
            {
                var expression = template.Substring(pos + 1, len - 2).Trim();
                try
                {
                    var compiledLambda = interpreter.Parse(expression, parameterDefs);
                    compiledLambdas.Add(compiledLambda);
                }
                catch
                {
                    compiledLambdas.Add(null); // Mark as failed
                }
            }

            // Build Expression tree manually
            try
            {
                // Create parameter expressions for the final lambda
                var parameters = variableTypes.Select(kvp =>
                    Expression.Parameter(kvp.Value, kvp.Key)).ToArray();

                // Create parameter mapping: DynamicExpresso parameters → our parameters
                var parameterMap = new Dictionary<ParameterExpression, ParameterExpression>();
                for (int i = 0; i < parameterDefs.Length; i++)
                {
                    var dynamicParam = parameterDefs[i].Expression;
                    var ourParam = parameters[i];
                    parameterMap[dynamicParam] = ourParam;
                }

                // StringBuilder local variable
                var sbVar = Expression.Variable(typeof(StringBuilder), "sb");
                var sbo = new StringBuilder();
                sbo.Append("Compiled: ");
                // Create new StringBuilder()
                var sbCtor = typeof(StringBuilder).GetConstructor(Type.EmptyTypes);
                var newSb = Expression.New(sbCtor);
                var assignSb = Expression.Assign(sbVar, newSb);

                var appendMethod = typeof(StringBuilder).GetMethod("Append", new[] { typeof(string) });
                var toStringMethod = typeof(StringBuilder).GetMethod("ToString", Type.EmptyTypes);

                // Build list of expressions for the block
                var blockExpressions = new List<Expression> { assignSb };

                int pos = 0;
                for (int i = 0; i < expressionLocations.Count; i++)
                {
                    var (exprPos, exprLen) = expressionLocations[i];

                    // Append literal text before expression
                    var literalText = template.Substring(pos, exprPos - pos);
                    if (!string.IsNullOrEmpty(literalText))
                    {
                        var appendLiteral = Expression.Call(sbVar, appendMethod, Expression.Constant(literalText));
                        blockExpressions.Add(appendLiteral);
                    }

                    // Append expression result
                    if (compiledLambdas[i] != null)
                    {
                        // Extract and rewrite the Lambda's expression tree
                        var lambdaExpression = compiledLambdas[i].Expression;
                        var rewriter = new ParameterReplacer(parameterMap);
                        var rewrittenExpr = rewriter.Visit(lambdaExpression);

                        // Call ToString() with null coalescing (only for reference types)
                        Expression toStringExpr;
                        var objToString = typeof(object).GetMethod("ToString");

                        if (rewrittenExpr.Type.IsValueType)
                        {
                            // Value types can't be null - just call ToString
                            var boxed = Expression.Convert(rewrittenExpr, typeof(object));
                            toStringExpr = Expression.Call(boxed, objToString);
                        }
                        else
                        {
                            // Reference types need null check
                            toStringExpr = Expression.Condition(
                                Expression.Equal(rewrittenExpr, Expression.Constant(null, rewrittenExpr.Type)),
                                Expression.Constant(""),
                                Expression.Call(rewrittenExpr, objToString)
                            );
                        }

                        var appendExpr = Expression.Call(sbVar, appendMethod, toStringExpr);
                        blockExpressions.Add(appendExpr);
                    }
                    else
                    {
                        // If compilation failed, append as literal
                        var expression = template.Substring(exprPos, exprLen);
                        var appendLiteral = Expression.Call(sbVar, appendMethod, Expression.Constant($"{{{expression}}}"));
                        blockExpressions.Add(appendLiteral);
                    }

                    pos = exprPos + exprLen;
                }

                // Append any remaining literal text
                if (pos < template.Length)
                {
                    var literalText = template.Substring(pos);
                    var appendLiteral = Expression.Call(sbVar, appendMethod, Expression.Constant(literalText));
                    blockExpressions.Add(appendLiteral);
                }

                // Final ToString()
                var finalToString = Expression.Call(sbVar, toStringMethod);
                blockExpressions.Add(finalToString);

                // Build block with StringBuilder variable
                var block = Expression.Block(
                    new[] { sbVar },
                    blockExpressions
                );

                // Create lambda expression
                var lambdaExpr = Expression.Lambda(block, parameters);

                // Compile to delegate
                var compiledFunc = lambdaExpr.Compile();

                return (dict) =>
                {
                    try
                    {
                        // Build parameter values array in correct order
                        var paramValues = parameterNames
                            .Select(name => dict.ContainsKey(name) ? dict[name] : null)
                            .ToArray();

                        // Invoke compiled expression
                        return (string)compiledFunc.DynamicInvoke(paramValues);
                    }
                    catch (Exception ex)
                    {
                        return $"{template} (Evaluation failed: {ex.Message})";
                    }
                };
            }
            catch (Exception ex)
            {
                // Fallback if compilation fails
                return _ => $"{template} (Compilation failed: {ex.Message})";
            }
        }

        /// <summary>
        /// Expression visitor that replaces parameter references.
        /// Maps DynamicExpresso's ParameterExpressions to our outer lambda's parameters.
        /// </summary>
        private class ParameterReplacer : ExpressionVisitor
        {
            private readonly Dictionary<ParameterExpression, ParameterExpression> map;

            public ParameterReplacer(Dictionary<ParameterExpression, ParameterExpression> map)
            {
                this.map = map;
            }

            protected override Expression VisitParameter(ParameterExpression node)
            {
                return map.TryGetValue(node, out var replacement) ? replacement : node;
            }
        }

        private static bool IsKeyword(string identifier)
        {
            var keywords = new HashSet<string>
            {
                "true", "false", "null", "new", "typeof", "default",
                "int", "string", "bool", "double", "float", "decimal",
                "DateTime", "Math", "Guid", "var"
            };

            return keywords.Contains(identifier);
        }
    }
}
