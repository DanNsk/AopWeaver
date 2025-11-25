using System;

namespace Aop.TestServices
{
    public class RedisCacheService : ICacheService
    {
        public void CacheData(string data)
        {
            Console.WriteLine($"RedisCacheService executed - Lifetime: Singleton - Key: redis - Data: {data}");
        }
    }
}
