# EF Core: transactions, outbox, idempotency

```shell
dotnet add package VeloMediator.EntityFrameworkCore
```

```csharp
builder.Services.AddDbContext<ShopDb>(o => o.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure()));
builder.Services.AddMediatorDatabase<ShopDb>();
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    // logging, validation, authorization, caching, resilience
    .AddBehavior(typeof(TransactionBehavior<,>))
    .AddBehavior(typeof(IdempotencyBehavior<,>)));
```

For the outbox and idempotency, the context needs three tables and a sequence. Add this line and a migration:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddMediatorTables(); // or AddMediatorTables("messaging")
```

| Part | Works with |
|---|---|
| Transactions and domain events | every relational provider of EF Core |
| Outbox, inbox, idempotency | SQL Server and PostgreSQL. Tested on SQL Server 2022 and PostgreSQL 17 |

[A program to try](../../samples/OutboxSample)

## Transactions

Every command runs in one transaction. Queries do not.

- **Success:** the behavior calls `SaveChangesAsync` and commits. The handler does not have to save. It may, for example to get a number that the database chooses.
- **Exception, or a response with a `Failure`:** everything is taken back, also what the handler had already saved. The context forgets its changes, so the next command in the same scope does not save them by accident.
- **A command that is sent by a handler** joins the transaction. If it fails and the outer command reports success anyway, there is an exception and nothing is saved.
- **A transaction that you began yourself** is joined and left open.
- **Cancellation** takes everything back until the commit starts. The commit itself is not canceled, because nobody could say whether it happened.

### Retries

With `EnableRetryOnFailure`, the **whole handler** runs again after a transient error such as a deadlock, with a new transaction and an empty change tracker. So keep calls to other systems, such as a mail server, out of the handler. That is what the outbox is for.

If the connection is lost during the commit, the change may have been saved or not. The command is then not repeated, and you get a `CommitOutcomeUnknownException`. A client that sends the same idempotency key again gets the right answer in both cases.

## Domain events

An entity collects what has happened to it. The type of the event says when its handlers run:

| Type | Handlers run | When a handler fails |
|---|---|---|
| `IDomainEvent` | **inside** the transaction, right before the changes are saved | the whole command is taken back |
| `IOutboxMessage` | **after** the commit, in the background | it is repeated until it succeeds or is given up |

```csharp
public sealed class Order : IHasDomainEvents
{
    private readonly List<INotification> _events = [];

    public void Cancel()
    {
        IsCancelled = true;
        _events.Add(new StockReleased(Product, Count));       // IDomainEvent
        _events.Add(new CancellationMailDue(Id, Customer));   // IOutboxMessage
    }

    public IReadOnlyCollection<INotification> DomainEvents => _events;

    public void ClearDomainEvents() => _events.Clear();
}
```

- Handlers of domain events use the same `DbContext`, and may change entities that raise further events. They do not have to save.
- Events are read when the context saves. An `ExecuteUpdate` goes past the entities, so it raises nothing.
- If the database chooses the key of a new entity, the event is created before the key exists. Use a `Guid` that you create yourself, or save first and raise the event after that.
- `AddMediatorTables` tells EF Core that `DomainEvents` is not a relationship. Without the tables, write `modelBuilder.Ignore<INotification>()`.

## Outbox

Sending a mail after the commit loses it when the process stops in between. Sending it before the commit may announce something that never happened. The outbox stores the message **in the same commit** as the data, and a background worker delivers it.

```csharp
[MessageName("orders.cancellation-mail-due.v1")]
public sealed record CancellationMailDue(int OrderId, string Customer) : IOutboxMessage;

internal sealed class SendCancellationMail(IMailer mailer) : INotificationHandler<CancellationMailDue> { /* as always */ }
```

Raise it in an entity, or store it directly with `db.AddToOutbox(new CancellationMailDue(...))` before you save. Both also work outside of commands. Do not use `Publish`, which would skip the outbox ([VMED034](../diagnostics/VMED034.md)).

### At least once

**A message is delivered at least once, so a handler may see it again.** The package prevents what it can:

- Each handler runs in a transaction of its own. In the same transaction the *inbox* notes that this handler has finished this message. So changes that a handler makes **in the database** happen once, also when the process crashes in the middle.
- When one of several handlers fails, only that one is repeated.

What it cannot prevent: the mail server accepted the mail, and then the process crashed before the note was saved. If a second mail would be a problem, pass an identifier that the other system recognizes.

There is no guaranteed order between messages, unless you ask for it.

### In order

Some messages must not overtake each other: "address changed" twice, or "stock is 5" and "stock is 3". Give them a key (since 1.0.0-preview.4):

```csharp
[MessageName("stock.changed.v1")]
public sealed record StockChanged(int ProductId, int Count) : IOrderedMessage
{
    string IOrderedMessage.OrderingKey => $"product:{ProductId}"; // explicit, so it is not part of the stored JSON
}
```

- Messages with the same key are delivered one after the other, in the order in which they were saved, over all servers and all message types. The next one starts when **all handlers** of the one before have finished. Other keys do not wait.
- **A message that fails stops its key**, during the pauses between attempts and also after it was given up. Delivering the later ones would break the order for good. Repair the reason and call `RetryOutboxMessageAsync`, or drop the message with `CancelOutboxMessageAsync`. So watch `GivenUp`.
- Two commands that run at the same time have no order. If theirs matters, let them change the same row with a concurrency token.
- Choose a narrow key, such as one order or one product. Everything under one key goes through one at a time.
- A message for later cannot have a key, because all others would wait for it.

### Who caused it?

The table also holds the `UserId` and `GroupId` of the [`IRequestUser`](ready-made-behaviors.md) at the time when the message was stored (since 1.0.0-preview.4). The handlers get them back: before a handler or its `DbContext` is created, the worker calls `Restore` on your `IRequestUser`, if it implements `IRestorableRequestUser`.

```csharp
internal sealed class CurrentUser(IHttpContextAccessor http) : IRestorableRequestUser
{
    private (string? User, string? Group)? _restored;

    public string? UserId => _restored is { } r ? r.User : http.HttpContext?.User.FindFirst("sub")?.Value;

    public string? GroupId => _restored is { } r ? r.Group : http.HttpContext?.User.FindFirst("tenant")?.Value;

    public void Restore(string? userId, string? groupId) => _restored = (userId, groupId);
}
```

- The one from [`AddHttpRequestUser`](aspnetcore.md#who-sends-the-request) does it already. So audit entries and tenant filters are right in the handlers too, and in the messages that these store.
- **Only identifiers are stored, no permissions.** Permissions may change until the delivery, so an `IPermissionChecker` over `HttpContext` answers "not signed in" in a handler. Check the permission in the command that stores the message.
- A context from `AddDbContextPool` belongs to no scope, so outside of a command its messages have no user.
- The identifiers stay in the table as long as the message.

### Several servers, errors, crashes

- Any number of servers may run the worker. They lock rows with `FOR UPDATE SKIP LOCKED` or `UPDLOCK, READPAST, ROWLOCK`, so they share the work without waiting for each other.
- A worker *leases* a message for a limited time, 5 minutes by default. If the server dies, another one takes over when that time has passed. Handlers are canceled shortly before the end of the lease, so they must respect their cancellation token and be faster than that.
- After an error, the pause grows from 5 seconds to at most 1 hour. After 10 attempts the message is given up: it stays in the table with `GivenUpAt`, an error is logged, and `db.RetryOutboxMessageAsync(id)` delivers it again after you have fixed the reason.
- **New messages go first.** While the application gets more messages than it can deliver, those that wait for another attempt or for their time come later than planned. Watch the [status](#watching-it), and raise `Parallelism` or add a server.
- On shutdown, running handlers may finish as long as the host waits. After that they are canceled, and their messages go to the next server at once.
- Traces continue from the command to the handler, and to the messages that the handler itself creates.

```csharp
builder.Services.AddMediatorDatabase<ShopDb>(o =>
{
    o.Parallelism = 8;                          // messages at the same time in this process; default 4
    o.PollingInterval = TimeSpan.FromSeconds(5); // only for messages of other servers and for retries; default 2 s
    o.Lease = TimeSpan.FromMinutes(10);
    o.MaxAttempts = 20;
    o.KeepDelivered = TimeSpan.FromDays(1);     // default 7 days
    o.RunWorker = false;                        // in programs that only write
});
```

A message from the same process is delivered right after its commit; the worker does not wait for the next poll. That signal is only sent when the behavior commits, or when `SaveChanges` runs without a transaction. After a commit of your own, the next poll finds the message.

### Later, not now

A message can wait for its time (since 1.0.0-preview.4): a reminder tomorrow, or the end of a reservation in 15 minutes.

```csharp
var reminder = db.AddToOutbox(new PaymentReminderDue(order.Id), clock.GetUtcNow().AddDays(1)); // returns the identifier
await db.CancelOutboxMessageAsync(reminder, cancellationToken);                                // when it was paid in time
```

- It is stored in the same commit as your data, survives a restart, and is delivered by the next poll after its time.
- An entity that raises events cannot choose a time. Raise an `IDomainEvent`, and call `AddToOutbox` in its handler. It is the same transaction.
- `CancelOutboxMessageAsync` belongs to your transaction, and answers false when the delivery has started. So let the handler check whether the reminder is still needed.
- `AddToOutbox` without a time returns the identifier too (since 1.0.0), for example to look for the message in the table.
- For something that happens every night, use a [recurring command](#recurring-commands). This is for one message at one time.

### Watching it

A message that was given up waits for a person, and somebody must hear about it (since 1.0.0-preview.4):

```csharp
var status = await db.GetOutboxStatusAsync(cancellationToken);
```

| Property | Meaning |
|---|---|
| `Waiting`, `OldestWaiting` | Could be delivered now. If the oldest one has waited for minutes, the workers do not keep up or do not run |
| `Running` | Handlers are at work |
| `Retrying` | Failed, and waits for the next attempt |
| `Scheduled` | Meant for later |
| `GivenUp` | Failed too often. `db.RetryAllOutboxMessagesAsync()` delivers all of them again, `RetryAllOutboxMessagesAsync("orders.receipt-due.v1")` those with this name, and `CancelOutboxMessageAsync(id)` deletes one |

A health check of ASP.NET Core:

```csharp
internal sealed class OutboxCheck(ShopDb db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var status = await db.GetOutboxStatusAsync(cancellationToken);
        return status.GivenUp == 0 && status.OldestWaiting < TimeSpan.FromMinutes(5)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded($"{status.GivenUp} messages were given up, the oldest one waits for {status.OldestWaiting}.");
    }
}

builder.Services.AddHealthChecks().AddCheck<OutboxCheck>("outbox");
```

The worker reports the same as [metrics](observing.md), every 15 seconds and only while somebody listens: `velomediator.outbox.messages` with the tag `velomediator.outbox.state`, and `velomediator.outbox.oldest_waiting` in seconds. The tag `velomediator.outbox.context` is the name of the context. **Every server reports the numbers of the whole database**, so take the maximum over the servers, not the sum.

### Without a worker, and in tests

`DeliverOutboxAsync` delivers everything that is due now and returns when nothing is left (since 1.0.0-preview.4). See [testing](testing.md#the-outbox). It also suits a program that is started from time to time, with `RunWorker = false`.

### Names and versions

The table holds the name from `[MessageName]`, never the name of a class. You can rename and move the class. Only types with a handler in this application can be created from the table, so a changed row cannot load any other type.

Properties may be added if old messages without them still make sense. For any other change, add a class with the next version (`...v2`) and keep the old one until the old messages are gone. During a rolling update an old server may meet a new name. It tries again later, so a new server gets the message.

**The build can watch over this** (since 1.0.0-preview.4). Run this once and commit the file `stored-messages.txt` that it writes beside each project with outbox messages:

```shell
dotnet build -p:VeloMediatorUpdateStoredMessages=true
```

From then on, a change that stored messages cannot follow is a warning ([VMED038](../diagnostics/VMED038.md)), for example a new property without a default value, or a renamed one. After a harmless change, the build asks you to run the command again ([VMED039](../diagnostics/VMED039.md)). The command never records a breaking change. What a `JsonConverter` of your own writes is not checked.

Messages are stored as readable JSON until they are cleaned up. Store identifiers rather than personal data. Logs only contain the name, the identifier and the exception. **The exception is logged as your handler threw it**, so do not put content into its text.

## Recurring commands

A command that runs by a schedule, however many servers there are (since 1.0.0-preview.4):

```csharp
builder.Services.AddRecurringCommand("shop.delete-old-baskets", "0 2 * * *", at => new DeleteOldBaskets(at.AddDays(-30)), o =>
{
    o.TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"); // default UTC
    o.UserId = "system";                                                 // for IRequestUser; default nobody
});

protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddMediatorTables().AddRecurringCommandTable(); // then a migration
```

It is an ordinary command with all behaviors. `at` is the time for which the run was planned, so a late run still works on the right day.

| Schedule | Runs |
|---|---|
| `0 2 * * *` | every night at two |
| `*/15 8-17 * * MON-FRI` | every 15 minutes during office hours |
| `30 6 1 * *` | on the first of the month at half past six |
| `@hourly`, `@daily`, `@weekly`, `@monthly`, `@yearly` | at the start of each |

The fields are minute, hour, day of the month, month, day of the week. If both days are given, one of them is enough, as in cron. A schedule that is not valid is an exception when the application starts.

- **One server runs it.** The end of the run is noted in the transaction of the command. So its changes in the database happen once for each run, also when the process crashes in the middle: another server repeats the run after about a minute. Without `TransactionBehavior`, or for calls to other systems, a run may happen twice after a crash.
- **It never overlaps with itself.** Runs that were missed, because a run took too long or no server was up, count once. With `SkipAfter`, a run that is too late is left out.
- **A failed run** is repeated: 3 attempts, with pauses of 1 and 2 minutes. Then an error is logged and the schedule goes on. An attempt may take 1 hour (`TimeLimit`).
- It starts up to 10 seconds after its time.
- `db.RunRecurringCommandNowAsync("shop.delete-old-baskets")` runs it now, for example from an administration page. The table `RecurringCommands` shows the next time, the last success and the last error.
- **When the clock changes:** a run at 02:30 in the night without that hour happens at 03:30. In the night with two of them, it runs once.
- If you change the schedule, the new one counts as soon as a new server starts. An old server that restarts during a rolling update may put its schedule back; the new servers correct that after 10 minutes.
- With `[RequirePermission]` on the command, your checker must accept the user that you set in `UserId`.

## Idempotency

A user presses the button twice, or a client repeats a request because the answer was lost. With a key from the client, the command runs once, and each repetition gets the stored answer:

```csharp
public sealed record PlaceOrder(string IdempotencyKey, string Product) : ICommand<Result<int>>, IIdempotent;

app.MapPost("/orders", (OrderBody body, [FromHeader(Name = "Idempotency-Key")] string key, ISender sender, CancellationToken ct)
    => sender.Send(new PlaceOrder(key, body.Product), ct));
```

| Situation | Answer |
|---|---|
| Same user, command, key and content | The stored response. The handler does not run |
| Same key, other content | `Failure` of kind `Conflict`, code `idempotency.key-reused` |
| Two at the same time | The second one waits for the first, then gets its response |
| The first one failed | Nothing was stored. The command may be sent again with the same key |
| No key, or more than 200 characters | `Failure` of kind `Validation`, code `idempotency.key-invalid` |

- The key is stored in the transaction of the command. There is no moment at which only one of the two exists.
- Keys belong to a user, so register an [`IRequestUser`](ready-made-behaviors.md). **All users without a sign-in share their keys**; make the keys hard to guess there, for example a random `Guid`.
- The response is stored as JSON for 1 day (`KeepResponses`). After that, the same key runs the command again. A type that JSON cannot read back is an exception on the first call, not on the first repetition. Your own `Result` type probably needs a constructor that JSON can use, or a `JsonConverter`; `o.Json` takes the settings.
- Without `Failure` support in the response type, the failures above are exceptions.

## Several contexts

Say which project uses which context:

```csharp
builder.Services.AddMediatorDatabase<OrdersDb>(o => o.ForProjectOf<OrdersModule>());
builder.Services.AddMediatorDatabase<BillingDb>(o => o.ForProjectOf<BillingModule>());
```

A command uses the context of its project. An outbox handler uses the context of the project that contains the handler, and its inbox entry is stored there. So a message can go from one database to another, and the work of the handler still happens once. A single transaction over two databases is not possible.

## Moving from 1.0.0-preview.3

The outbox table gets the columns `UserId`, `GroupId`, `OrderingKey` and `Position`, an index, and the sequence `OutboxPositions`. Add a migration and apply it **before** the new version starts. The tables for recurring commands and the audit are new and only needed if you use them. All new columns are optional, so servers with the old version keep working during a rolling update. Use `IOrderedMessage` only when no old server is left, because an old worker does not know about the order.

## Limits

- EF Core itself does not fully support native AOT, so this package does not claim to.
- This is not a message queue between different applications. To reach one, publish to it in an outbox handler.

Next: [failures in ASP.NET Core](aspnetcore.md)
