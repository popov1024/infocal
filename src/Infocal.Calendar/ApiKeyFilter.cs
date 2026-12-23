using System.Security.Cryptography;
using System.Text;

namespace Infocal.Calendar;

internal static class ApiKeyFilter
{
    public static RouteHandlerBuilder RequireApiKey(this RouteHandlerBuilder builder, string expectedKey)
    {
        builder.AddEndpointFilter(async (context, next) =>
        {
            var request = context.HttpContext.Request;
            var providedKey = request.Headers["X-Api-Key"].FirstOrDefault();

            if (string.IsNullOrEmpty(providedKey) || !KeysEqual(providedKey, expectedKey))
                return Results.Unauthorized();

            return await next(context);
        });
        return builder;
    }

    // Сравниваем хэши постоянным временем, чтобы длина/содержимое ключа не утекали по таймингу.
    private static bool KeysEqual(string provided, string expected)
    {
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
    }
}
