using System.Collections.Concurrent;

namespace Aop.Runtime
{
    /// <summary>
    /// Execution context for logging-enabled methods.
    /// Caches compiled templates and manages execution with logging.
    /// </summary>
    public class AutoLogContext
    {
        private static readonly ConcurrentDictionary<string, Func<Dictionary<string, object>, string>>
            templateCache = new();

        private readonly string messageTemplate;
        private readonly IList<(int pos, int len)> expressionLocations;
        private readonly IDictionary<string, (Type Type, object Value)> variables;
        private readonly bool suppressFault;
        private readonly Func<Dictionary<string, object>, string> compiledTemplate;

        /// <summary>
        /// Creates a new logging context with template, typed variables, and fault suppression setting.
        /// Variables dictionary contains tuples of (Type, Value) and is pre-populated with status, result, exception.
        /// </summary>
        /// <param name="template">Message template with {expression} patterns</param>
        /// <param name="expressionLocations">List of (position, length) for each expression in the template</param>
        /// <param name="vars">Dictionary of variables with their types and values</param>
        /// <param name="suppressFault">Whether to suppress exceptions and return default values</param>
        public AutoLogContext(string template, IList<(int pos, int len)> expressionLocations, IDictionary<string, (Type, object)> vars, bool suppressFault)
        {
            this.expressionLocations = expressionLocations ?? [];
            messageTemplate = template ?? string.Empty;
            variables = vars ?? new Dictionary<string, (Type, object)>();
            this.suppressFault = suppressFault;

            // Get or compile template delegate from cache
            // Cache key includes template text and variable types
            if (!string.IsNullOrEmpty(template))
            {
                // Extract types from tuples for caching
                var varTypes = variables.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Type);
                var cacheKey = BuildCacheKey(template, varTypes);
                compiledTemplate = templateCache.GetOrAdd(cacheKey, _ => AutoLogHelper.CompileTemplate(template, expressionLocations, varTypes));
            }
        }

        /// <summary>
        /// Builds cache key from template and variable types.
        /// Format: "template|varName1:TypeName1|varName2:TypeName2|..."
        /// </summary>
        private static string BuildCacheKey(string template, Dictionary<string, Type> varTypes)
        {
            if (varTypes == null || varTypes.Count == 0)
                return template;

            var sb = new System.Text.StringBuilder(template);
            foreach (var kvp in varTypes.OrderBy(x => x.Key))
            {
                sb.Append('|').Append(kvp.Key).Append(':').Append(kvp.Value.FullName);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Executes an action with logging (void methods).
        /// </summary>
        public void ExecuteWithLogging(Action action)
        {
            Log("Starting", null, null);

            try
            {
                action();
                Log("Completed", null, null);
            }
            catch (Exception ex)
            {
                Log("Failed", null, ex);

                if (!suppressFault)
                {
                    throw;
                }
            }
        }

        /// <summary>
        /// Executes a function with logging (methods with return value).
        /// </summary>
        public T ExecuteWithLogging<T>(Func<T> func)
        {
            Log("Starting", null, null);

            try
            {
                T result = func();
                Log("Completed", result, null);
                return result;
            }
            catch (Exception ex)
            {
                Log("Failed", default(T), ex);

                if (!suppressFault)
                {
                    throw;
                }

                return default(T);
            }
        }

        /// <summary>
        /// Executes an async task with logging (async void methods).
        /// </summary>
        public async Task ExecuteWithLoggingAsync(Func<Task> func)
        {
            Log("Starting", null, null);

            try
            {
                await func().ConfigureAwait(false);
                Log("Completed", null, null);
            }
            catch (Exception ex)
            {
                Log("Failed", null, ex);

                if (!suppressFault)
                {
                    throw;
                }
            }
        }

        /// <summary>
        /// Executes an async task with logging (async methods with return value).
        /// </summary>
        public async Task<T> ExecuteWithLoggingAsync<T>(Func<Task<T>> func)
        {
            Log("Starting", null, null);

            try
            {
                T result = await func().ConfigureAwait(false);
                Log("Completed", result, null);
                return result;
            }
            catch (Exception ex)
            {
                Log("Failed", default(T), ex);

                if (!suppressFault)
                {
                    throw;
                }

                return default(T);
            }
        }

        private void Log(string status, object result, Exception exception)
        {
            if (string.IsNullOrEmpty(messageTemplate))
                return;

            try
            {
                // Update tuple values while preserving types
                variables["status"] = (variables["status"].Type, status);
                if (result != null)
                    variables["result"] = (variables["result"].Type, result);
                if (exception != null)
                    variables["exception"] = (variables["exception"].Type, exception);

                // Extract values from tuples for evaluation
                var valueDict = variables.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Value);
                var message = compiledTemplate(valueDict);
                Console.WriteLine(message);
            }
            catch (Exception ex)
            {
                // Fallback if evaluation fails
                Console.WriteLine($"{status} - {messageTemplate} (Logging failed: {ex.Message})");
            }
        }
    }
}
