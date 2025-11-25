using System;

namespace Aop.TestServices
{
    public class ScopedDataService : IDataService
    {
        public void ProcessData()
        {
            Console.WriteLine("ScopedDataService executed - Lifetime: Scoped");
        }
    }
}
