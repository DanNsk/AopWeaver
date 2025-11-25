using System;

namespace Aop
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class AutoLogAttribute : Attribute
    {
        public AutoLogAttribute()
        {
        }

        public AutoLogAttribute(string message)
        {
            Message = message;
        }

        public string Message { get; }

        public bool SuppressFault { get; set; }
    }
}
