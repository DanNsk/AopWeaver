using Mono.Cecil;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aop.Weaver
{
    /// <summary>
    /// Analyzes types and captures variable type information from methods.
    /// Responsible for mapping variable names to their Cecil TypeReference definitions.
    /// </summary>
    internal static class TypeAnalyzer
    {
        /// <summary>
        /// Captures type information for detected variables from template expressions.
        /// Searches through method parameters, properties, and fields to find matching variables.
        /// </summary>
        /// <param name="method">The method being analyzed</param>
        /// <param name="usedVariables">List of variable names extracted from the template</param>
        /// <returns>Dictionary mapping variable names (case-insensitive) to their Cecil TypeReference</returns>
        public static Dictionary<string, TypeReference> CaptureVariableTypes(MethodDefinition method, IList<string> usedVariables)
        {
            var variableTypes = new Dictionary<string, TypeReference>(StringComparer.OrdinalIgnoreCase);

            // Build a flattened list of accessible members (fields and properties) from the type hierarchy
            // Static methods can only access static members, instance methods can access both
            var typeHierarchy = method.DeclaringType.GetTypeHierarchy();

            List<IMemberDefinition> memberDefinitionList;
            if (method.IsStatic)
            {
                // Static methods: only static fields and properties
                memberDefinitionList = [
                    .. typeHierarchy.SelectMany<TypeDefinition, IMemberDefinition>(t => t.Fields.Where(f => f.IsStatic))
                        .Concat(typeHierarchy.SelectMany(t => t.Properties.Where(p => p.GetMethod?.IsStatic == true)))
                        .Cast<IMemberDefinition>()
                ];
            }
            else
            {
                // Instance methods: both static and instance fields and properties
                memberDefinitionList = [
                    .. typeHierarchy.SelectMany<TypeDefinition, IMemberDefinition>(t => t.Fields)
                        .Concat(typeHierarchy.SelectMany(t => t.Properties))
                        .Cast<IMemberDefinition>()
                ];
            }

            foreach (var varName in usedVariables)
            {
                // Special case: 'this' refers to the declaring type instance
                if (varName.Equals("this", StringComparison.OrdinalIgnoreCase) && !method.IsStatic)
                {
                    variableTypes[varName] = method.DeclaringType;
                }
                else
                {
                    // Check method parameters first (most common case)
                    var param = method.Parameters.FirstOrDefault(p => p.Name.Equals(varName, StringComparison.OrdinalIgnoreCase));
                    if (param != null)
                    {
                        variableTypes[varName] = param.ParameterType;
                    }
                    else
                    {
                        // Check properties and fields from the type hierarchy
                        var member = memberDefinitionList.FirstOrDefault(m => m.Name.Equals(varName, StringComparison.OrdinalIgnoreCase));

                        if (member is PropertyDefinition memberProp)
                        {
                            variableTypes[varName] = memberProp.PropertyType;
                        }
                        else if (member is FieldDefinition memberFld)
                        {
                            variableTypes[varName] = memberFld.FieldType;
                        }
                    }
                }
            }

            return variableTypes;
        }

        /// <summary>
        /// Determines the result type for a method, handling special cases.
        /// Extracts T from Task&lt;T&gt;, returns object for void and Task.
        /// </summary>
        /// <param name="method">The method to analyze</param>
        /// <returns>TypeReference representing the logical result type</returns>
        public static TypeReference GetResultType(MethodDefinition method)
        {
            if (method.ReturnType.FullName == "System.Void")
            {
                return method.Module.ImportReference(typeof(object));
            }
            else if (method.ReturnType.FullName.StartsWith("System.Threading.Tasks.Task`1"))
            {
                // For Task<T>, extract T from the generic argument
                return ((GenericInstanceType)method.ReturnType).GenericArguments[0];
            }
            else if (method.ReturnType.FullName == "System.Threading.Tasks.Task")
            {
                return method.Module.ImportReference(typeof(object));
            }
            else
            {
                return method.ReturnType;
            }
        }

        /// <summary>
        /// Checks if a type is Task or Task&lt;T&gt;.
        /// </summary>
        public static bool IsTaskType(TypeReference returnType)
        {
            if (returnType.FullName == "System.Threading.Tasks.Task")
                return true;

            if (returnType.FullName.StartsWith("System.Threading.Tasks.Task`1"))
                return true;

            return false;
        }
    }
}
