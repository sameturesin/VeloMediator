using VeloMediator;

namespace TemplateNamespace;

/// <summary>Only reads.</summary>
public sealed record TemplateName : IQuery<TemplateResponse>;

internal sealed class TemplateNameHandler : IRequestHandler<TemplateName, TemplateResponse>
{
    public ValueTask<TemplateResponse> Handle(TemplateName request, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }
}
