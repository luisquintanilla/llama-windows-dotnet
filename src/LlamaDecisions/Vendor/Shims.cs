// Minimal stand-ins for the dotnet/extensions internal helpers that the vendored decision code uses.
// They keep the vendored files byte-for-byte close to upstream.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Microsoft.Shared.DiagnosticIds
{
    internal static class DiagnosticIds
    {
        internal const string UrlFormat = "https://aka.ms/dotnet-extensions-warnings/{0}";

        internal static class Experiments
        {
            internal const string AIDecisions = "MEAI001";
        }
    }
}

namespace Microsoft.Shared.Diagnostics
{
    internal static class Throw
    {
        public static T IfNull<T>([NotNull] T argument, [CallerArgumentExpression(nameof(argument))] string paramName = "")
        {
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }

            return argument;
        }

        public static string IfNullOrWhitespace([NotNull] string? argument, [CallerArgumentExpression(nameof(argument))] string paramName = "")
        {
            if (argument is null)
            {
                throw new ArgumentNullException(paramName);
            }

            if (string.IsNullOrWhiteSpace(argument))
            {
                throw new ArgumentException("Argument is empty or whitespace.", paramName);
            }

            return argument;
        }

        [DoesNotReturn]
        public static void ArgumentException(string paramName, string message) =>
            throw new ArgumentException(message, paramName);

        [DoesNotReturn]
        public static void ArgumentOutOfRangeException(string paramName, object? actualValue, string message) =>
            throw new ArgumentOutOfRangeException(paramName, actualValue, message);
    }
}
