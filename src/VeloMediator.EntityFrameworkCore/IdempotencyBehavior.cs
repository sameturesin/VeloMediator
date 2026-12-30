using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore.Internal;
using VeloMediator.Internal;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>
/// Runs an <see cref="IIdempotent"/> command once for each user and key. A repetition gets the stored response. The key is stored in the
/// transaction of the command, so add this behavior right after <see cref="TransactionBehavior{TRequest,TResponse}"/>.
/// </summary>
/// <remarks>A command that failed is not remembered and may be sent again with the same key.</remarks>
/// <typeparam name="TRequest">The type of the command.</typeparam>
/// <typeparam name="TResponse">The type of the response. JSON must be able to write and read it.</typeparam>
[Honors(typeof(IIdempotent))]
public sealed class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    private const int MaxKeyLength = 200;

    private readonly IServiceProvider _services;
    private readonly IRequestUser? _user;

    /// <summary>Creates the behavior.</summary>
    /// <param name="services">The scope of the command.</param>
    /// <param name="user">Who sends the command. The keys of different users never meet.</param>
    public IdempotencyBehavior(IServiceProvider services, IRequestUser? user = null) => (_services, _user) = (services, user);

    /// <inheritdoc />
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => request is IIdempotent idempotent ? Once(idempotent.IdempotencyKey, request, next, cancellationToken) : next.Invoke(request, cancellationToken);

    private async ValueTask<TResponse> Once(string? key, TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > MaxKeyLength)
        {
            return next.Fail(new Failure(FailureKind.Validation, "idempotency.key-invalid", $"An idempotency key with 1 to {MaxKeyLength} characters is needed."));
        }

        var user = _user ?? throw new InvalidOperationException($"'{typeof(TRequest)}' is idempotent for each user. Register a service for IRequestUser.");
        var database = DatabaseServices.Find(_services, typeof(TRequest));
        var context = database.Resolve(_services);
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("IdempotencyBehavior needs the transaction of the command. Add TransactionBehavior before it.");
        }

        var name = typeof(TRequest).GetCustomAttribute<MessageNameAttribute>()?.Name ?? TypeNames.Full(typeof(TRequest));
        var id = Hash(user.UserId is null ? "0" : "1", user.UserId ?? "", name, key);
        var content = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, database.Options.Json));
        if (!await Dialect.Of(context).TryAddIdempotency(context, id, content, name, cancellationToken).ConfigureAwait(false))
        {
            return await Repeat(context, id, content, database.Options.Json, next, cancellationToken).ConfigureAwait(false);
        }

        var response = await next.Invoke(request, cancellationToken).ConfigureAwait(false);
        if (response is not IHasFailure { Failure: not null })
        {
            var json = JsonSerializer.Serialize(response, database.Options.Json);
            CheckReadable(json, database.Options.Json);
            await context.Set<IdempotencyEntry>().Where(e => e.Id == id).ExecuteUpdateAsync(s => s.SetProperty(static e => e.Response, json), cancellationToken).ConfigureAwait(false);
        }

        return response; // after a failure, the transaction takes the key back
    }

    private static async ValueTask<TResponse> Repeat(DbContext context, byte[] id, byte[] content, JsonSerializerOptions json, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var first = await context.Set<IdempotencyEntry>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
        return first switch
        {
            not null when !first.ContentHash.AsSpan().SequenceEqual(content)
                => next.Fail(new Failure(FailureKind.Conflict, "idempotency.key-reused", "This idempotency key was used for a request with other content.")),
            { Response: { } response } => JsonSerializer.Deserialize<TResponse>(response, json)!,

            // It was just deleted because of its age, or the same command is sent twice in one transaction.
            _ => next.Fail(new Failure(FailureKind.Unavailable, "idempotency.in-progress", "The first request with this idempotency key has no response yet.")),
        };
    }

    // Only the repetition reads the response. Without this check, a type that JSON cannot read would be noticed in production.
    private static void CheckReadable(string json, JsonSerializerOptions options)
    {
        try
        {
            if (JsonSerializer.Serialize(JsonSerializer.Deserialize<TResponse>(json, options), options) == json)
            {
                return;
            }
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            throw Unreadable(e);
        }

        throw Unreadable(null);

        static InvalidOperationException Unreadable(Exception? e) => new(
            $"'{typeof(TResponse)}' is the response of an idempotent command, but JSON cannot write it and read it again without a loss. Give the type a JsonConverter or a constructor that JSON can use.", e);
    }

    // With the length in front of each part, two different lists of parts never give the same bytes.
    private static byte[] Hash(params ReadOnlySpan<string> parts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach (var part in parts)
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        return hash.GetHashAndReset();
    }
}
