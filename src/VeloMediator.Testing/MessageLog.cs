namespace VeloMediator.Testing;

/// <summary>The messages that passed a mediator, with assertions about them. Safe to use from several threads.</summary>
public abstract class MessageLog
{
    private readonly Lock _lock = new();
    private readonly List<(object Message, bool IsPublished)> _messages = [];

    private protected MessageLog()
    {
    }

    /// <summary>All sent and published messages in their order.</summary>
    public IReadOnlyList<object> Messages
    {
        get
        {
            lock (_lock)
            {
                return [.. _messages.Select(static m => m.Message)];
            }
        }
    }

    /// <summary>The requests and stream queries of a type that were sent, in their order.</summary>
    /// <typeparam name="T">The type, or a base type or interface.</typeparam>
    /// <returns>The messages.</returns>
    public IReadOnlyList<T> Sent<T>() => Find<T>(isPublished: false);

    /// <summary>The notifications of a type that were published, in their order.</summary>
    /// <typeparam name="T">The type, or a base type or interface.</typeparam>
    /// <returns>The messages.</returns>
    public IReadOnlyList<T> Published<T>() => Find<T>(isPublished: true);

    /// <summary>Fails when no such request was sent.</summary>
    /// <typeparam name="T">The type of the request.</typeparam>
    /// <param name="match">What the request must look like. Without it any request of the type is accepted.</param>
    /// <returns>The first match, for further checks.</returns>
    /// <exception cref="MessageAssertionException">There is no match.</exception>
    public T ShouldHaveSent<T>(Func<T, bool>? match = null) => First(isPublished: false, match);

    /// <summary>Fails when no such notification was published.</summary>
    /// <typeparam name="T">The type of the notification.</typeparam>
    /// <param name="match">What the notification must look like. Without it any notification of the type is accepted.</param>
    /// <returns>The first match, for further checks.</returns>
    /// <exception cref="MessageAssertionException">There is no match.</exception>
    public T ShouldHavePublished<T>(Func<T, bool>? match = null) => First(isPublished: true, match);

    /// <summary>Fails when such a request was sent.</summary>
    /// <typeparam name="T">The type of the request.</typeparam>
    /// <param name="match">Which requests are meant. Without it all requests of the type.</param>
    /// <exception cref="MessageAssertionException">There is a match.</exception>
    public void ShouldNotHaveSent<T>(Func<T, bool>? match = null) => None(isPublished: false, match);

    /// <summary>Fails when such a notification was published.</summary>
    /// <typeparam name="T">The type of the notification.</typeparam>
    /// <param name="match">Which notifications are meant. Without it all notifications of the type.</param>
    /// <exception cref="MessageAssertionException">There is a match.</exception>
    public void ShouldNotHavePublished<T>(Func<T, bool>? match = null) => None(isPublished: true, match);

    private protected void Record(object message, bool isPublished)
    {
        lock (_lock)
        {
            _messages.Add((message, isPublished));
        }
    }

    private List<T> Find<T>(bool isPublished)
    {
        lock (_lock)
        {
            return [.. _messages.Where(m => m.IsPublished == isPublished).Select(static m => m.Message).OfType<T>()];
        }
    }

    private T First<T>(bool isPublished, Func<T, bool>? match)
    {
        foreach (var message in Find<T>(isPublished))
        {
            if (match is null || match(message))
            {
                return message;
            }
        }

        throw Failure<T>(isPublished, match is null ? "Expected" : "Expected a match for", isPublished ? "to be published." : "to be sent.");
    }

    private void None<T>(bool isPublished, Func<T, bool>? match)
    {
        if (Find<T>(isPublished).Exists(m => match is null || match(m)))
        {
            throw Failure<T>(isPublished, "Did not expect", isPublished ? "to be published." : "to be sent.");
        }
    }

    private MessageAssertionException Failure<T>(bool isPublished, string start, string end)
    {
        var all = Find<object>(isPublished);
        return new($"{start} {typeof(T).Name} {end} {(isPublished ? "Published" : "Sent")}: {(all.Count == 0 ? "nothing" : string.Join(", ", all))}.");
    }
}
