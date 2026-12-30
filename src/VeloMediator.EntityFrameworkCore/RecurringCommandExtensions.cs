using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using VeloMediator.EntityFrameworkCore.Internal;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>Commands that run by a schedule, on one server at a time.</summary>
public static class RecurringCommandExtensions
{
    /// <summary>
    /// Sends a command again and again, by a schedule. However many servers there are, each run happens on one of them. The run is noted in
    /// the transaction of the command, so what the command changes in the database happens once for each run, also after a crash.
    /// </summary>
    /// <remarks>
    /// The context of the command needs <see cref="MediatorDatabaseExtensions.AddMediatorDatabase{TContext}"/> and
    /// <see cref="AddRecurringCommandTable"/>. A program with <see cref="MediatorDatabaseOptions.RunWorker"/> turned off runs nothing.
    /// </remarks>
    /// <typeparam name="TResponse">The response of the command. A failure in it, by <see cref="IHasFailure"/>, is a failed attempt.</typeparam>
    /// <param name="services">The services.</param>
    /// <param name="name">A permanent name for the table, for example <c>shop.delete-old-baskets</c>. At most 200 characters.</param>
    /// <param name="schedule">
    /// A cron expression: minute, hour, day of the month, month, day of the week. <c>0 2 * * *</c> is every night at two o'clock,
    /// <c>*/15 8-17 * * MON-FRI</c> every 15 minutes during office hours. Also <c>@hourly</c>, <c>@daily</c>, <c>@weekly</c>,
    /// <c>@monthly</c>, <c>@yearly</c>.
    /// </param>
    /// <param name="create">
    /// Creates the command for a run. It gets the time for which the run was planned, in the time zone of the schedule. It is also called
    /// once at the start of the application, to see the type of the command.
    /// </param>
    /// <param name="configure">Changes the settings.</param>
    /// <returns>The same services.</returns>
    /// <exception cref="ArgumentException">The name or the schedule is not valid, or the name is taken.</exception>
    public static IServiceCollection AddRecurringCommand<TResponse>(
        this IServiceCollection services, string name, string schedule, Func<DateTimeOffset, ICommand<TResponse>> create, Action<RecurringCommandOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, RecurringCommandEntry.MaxNameLength, nameof(name));
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(create);
        if (services.Any(d => d.ServiceType == typeof(RecurringCommand) && ((RecurringCommand)d.ImplementationInstance!).Name == name))
        {
            throw new ArgumentException($"There is already a recurring command with the name '{name}'.", nameof(name));
        }

        var options = new RecurringCommandOptions();
        configure?.Invoke(options);
        options.Validate();
        services.AddSingleton(new RecurringCommand(
            name,
            schedule,
            options,
            create,
            static async (sender, command, ct) => await sender.Send((ICommand<TResponse>)command, ct).ConfigureAwait(false) is IHasFailure { Failure: { } failure } ? failure : null));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, RecurringWorker>());
        return services;
    }

    /// <summary>
    /// Adds the table for <see cref="AddRecurringCommand{TResponse}"/>. Call it in <c>OnModelCreating</c> and add a migration. Only needed in
    /// applications with recurring commands.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="schema">The schema of the table, or null for the default one.</param>
    /// <returns>The same model.</returns>
    public static ModelBuilder AddRecurringCommandTable(this ModelBuilder model, string? schema = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Entity<RecurringCommandEntry>(e =>
        {
            e.ToTable("RecurringCommands", schema);
            e.HasKey(static x => x.Name);
            e.Property(static x => x.Name).HasMaxLength(RecurringCommandEntry.MaxNameLength);
            e.Property(static x => x.Schedule).HasMaxLength(RecurringCommandEntry.MaxScheduleLength);
            e.Property(static x => x.LastError).HasMaxLength(400);
        });
        return model;
    }

    /// <summary>
    /// Runs a recurring command as soon as possible instead of at its next time, usually within 10 seconds. After that, the schedule goes on.
    /// </summary>
    /// <param name="context">The context with the table.</param>
    /// <param name="name">The name of the recurring command.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>False when there is no such command, or when it is running.</returns>
    public static async Task<bool> RunRecurringCommandNowAsync(this DbContext context, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await context.Set<RecurringCommandEntry>().Where(e => e.Name == name && e.LeaseId == null).ExecuteUpdateAsync(
            static s => s.SetProperty(static e => e.PlannedFor, static e => DateTimeOffset.UtcNow).SetProperty(static e => e.DueAt, static e => DateTimeOffset.UtcNow).SetProperty(static e => e.Attempts, 0),
            cancellationToken).ConfigureAwait(false) == 1;
    }
}
