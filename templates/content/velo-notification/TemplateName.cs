using VeloMediator;

namespace TemplateNamespace;

/// <summary>Something that has happened.</summary>
[NotificationStrategy(PublishStrategy.TemplateStrategy)]
public sealed record TemplateName : INotification;

internal sealed class TemplateNameHandler : INotificationHandler<TemplateName>
{
    public ValueTask Handle(TemplateName notification, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }
}
