using System;

namespace Aop.TestServices
{
    public class SingletonMessageService : IMessageService
    {
        [Aop.AutoLog]
        public void PrintMessage()
        {
            Console.WriteLine("SingletonMessageService executed - Lifetime: Singleton");
        }
    }
}
