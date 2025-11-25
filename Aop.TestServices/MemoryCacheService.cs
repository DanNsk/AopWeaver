using System;

namespace Aop.TestServices
{
    public class MemoryCacheService : ICacheService
    {
        public void CacheData(string data)
        {
            Console.WriteLine($"MemoryCacheService executed - Lifetime: Singleton - Key: memory - Data: {data}");
        }
    }
}
