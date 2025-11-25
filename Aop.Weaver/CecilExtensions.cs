using Mono.Cecil;
using System.Collections.Generic;

namespace Aop.Weaver
{
    /// <summary>
    /// Extension methods for Mono.Cecil types.
    /// Provides helper functionality for navigating type hierarchies and metadata.
    /// </summary>
    internal static class CecilExtensions
    {
        /// <summary>
        /// Returns the complete type hierarchy for a type, including the type itself
        /// and all base types up to System.Object.
        /// Used to search for inherited properties and fields.
        /// </summary>
        /// <param name="type">The type to analyze</param>
        /// <returns>Enumerable of types from most derived to System.Object</returns>
        public static IEnumerable<TypeDefinition> GetTypeHierarchy(this TypeDefinition type)
        {
            var current = type;
            while (current != null)
            {
                yield return current;

                // Navigate to base type
                if (current.BaseType != null)
                {
                    try
                    {
                        current = current.BaseType.Resolve();
                    }
                    catch
                    {
                        // Stop if we can't resolve the base type (e.g., System.Object in different assembly)
                        break;
                    }
                }
                else
                {
                    break;
                }
            }
        }
    }
}
