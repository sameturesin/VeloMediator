using VeloMediator;

namespace TemplateNamespace;

/// <summary>Changes something.</summary>
public sealed record TemplateName : ICommand<TemplateResponse>;

internal sealed class TemplateNameHandler : IRequestHandler<TemplateName, TemplateResponse>
{
    public ValueTask<TemplateResponse> Handle(TemplateName request, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }
}
