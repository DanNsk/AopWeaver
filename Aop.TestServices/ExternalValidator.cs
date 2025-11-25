using System;

namespace Aop.TestServices
{
    public class ExternalValidator : IValidator
    {
        public bool Validate(object input)
        {
            Console.WriteLine($"ExternalValidator executed - Input valid: {input != null}");
            return input != null;
        }
    }
}
