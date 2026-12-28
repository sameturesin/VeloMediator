using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace VeloMediator.Migration;

/// <summary>Writes <c>AddMediator</c> with modules and behaviors in place of <c>AddMediatR</c>. Runs last, because it takes over parts that others have changed.</summary>
internal sealed class RegistrationRewriter(SourceFile file, TypeIndex index, IReadOnlyCollection<Project> projects)
{
    private readonly Edits _edits = file.Edits;

    public void Rewrite()
    {
        var calls = file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(static c => c.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddMediatR" }).ToArray();
        var behaviors = BehaviorsInContainer().ToArray();
        ReportOther(behaviors.Select(static b => b.Statement));
        for (var i = 0; i < calls.Length; i++)
        {
            Rewrite(calls[i], i == 0 ? behaviors : []);
        }

        if (calls.Length > 0)
        {
            foreach (var (statement, _) in behaviors)
            {
                var start = statement.SpanStart - file.IndentationOf(statement).Length;
                _edits.ReplaceAll(TextSpan.FromBounds(start, statement.FullSpan.End), "");
            }
        }
        else
        {
            foreach (var (statement, behavior) in behaviors)
            {
                file.Report(statement, $"VeloMediator does not look for behaviors in the container. Move this into AddMediator: m.{behavior}");
            }
        }
    }

    /// <summary>
    /// Registrations that are not a plain statement, such as a part of a chain of calls. They would still compile, and the behavior would never run.
    /// </summary>
    private void ReportOther(IEnumerable<ExpressionStatementSyntax> known)
    {
        var spans = known.Select(static s => s.Span).ToArray();
        foreach (var name in file.Root.DescendantNodes().OfType<GenericNameSyntax>().Where(n => n.Identifier.ValueText is "IPipelineBehavior" or "IStreamPipelineBehavior" && index.IsMediatR(file, n)))
        {
            var call = name.Ancestors().TakeWhile(static a => a is not (StatementSyntax or MemberDeclarationSyntax)).OfType<InvocationExpressionSyntax>().FirstOrDefault();
            var method = (call?.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText;
            var isInService = name.FirstAncestorOrSelf<ObjectCreationExpressionSyntax>() is { } created && TypeIndex.LastName(created.Type)?.Identifier.ValueText == "ServiceDescriptor";
            var isRegistration = isInService || method is "Transient" or "Scoped" or "Singleton" or "Describe" || (method is not null && (method.StartsWith("Add", StringComparison.Ordinal) || method.StartsWith("TryAdd", StringComparison.Ordinal)));
            if (isRegistration && !Array.Exists(spans, s => s.Contains(name.Span)) && !name.Ancestors().OfType<InvocationExpressionSyntax>().Any(static c => c.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddMediatR" }))
            {
                file.Report(name, "VeloMediator does not look for behaviors in the container, so this one would not run. Move it into AddMediator with AddBehavior.");
            }
        }
    }

    private void Rewrite(InvocationExpressionSyntax call, (ExpressionStatementSyntax Statement, string Behavior)[] inContainer)
    {
        List<string> pre = [], post = [], behaviors = [], other = [];
        List<Project> modules = [];
        var parameter = "m";
        foreach (var argument in call.ArgumentList.Arguments)
        {
            if (argument.Expression is LambdaExpressionSyntax lambda)
            {
                parameter = lambda is SimpleLambdaExpressionSyntax simple ? simple.Parameter.Identifier.ValueText : ((ParenthesizedLambdaExpressionSyntax)lambda).ParameterList.Parameters[0].Identifier.ValueText;
                foreach (var step in StepsOf(lambda, parameter))
                {
                    if (step is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax } part)
                    {
                        Read(part);
                    }
                    else if (step is AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax { Name.Identifier.ValueText: var option } } assignment)
                    {
                        ReadOption(option, assignment);
                    }
                    else
                    {
                        other.Add(_edits.Apply(step.Span));
                    }
                }
            }
            else
            {
                AddModules(argument.Expression); // before version 12: AddMediatR(assembly)
            }
        }

        // MediatR 12 runs pre-processors first, then post-processors around all behaviors. Of several post-processors the first one runs
        // first, so it has to be the innermost behavior.
        post.Reverse();
        string[] all =
        [
            .. inContainer.Where(b => b.Statement.SpanStart < call.SpanStart).Select(static b => b.Behavior),
            .. pre, .. post, .. behaviors,
            .. inContainer.Where(b => b.Statement.SpanStart > call.SpanStart).Select(static b => b.Behavior),
        ];
        string[] lines = [.. modules.Distinct().Where(static p => p.Module is not null).Select(p => $"AddModule<{ModuleName(p)}>()"), .. all];
        var name = ((MemberAccessExpressionSyntax)call.Expression).Name;
        var text = new StringBuilder("AddMediator(");
        var indentation = file.IndentationOf(call);
        if (other.Count > 0 || lines.Length == 0)
        {
            text.Append(parameter).Append(" =>").Append(file.NewLine).Append(indentation).Append('{').Append(file.NewLine);
            foreach (var line in other.Concat(lines.Select(l => $"{parameter}.{l};")))
            {
                text.Append(indentation).Append("    ").Append(line).Append(file.NewLine);
            }

            text.Append(indentation).Append('}');
        }
        else
        {
            text.Append("m => m").Append(lines.Length == 1 ? "." + lines[0] : string.Concat(lines.Select(l => $"{file.NewLine}{indentation}    .{l}")));
        }

        _edits.ReplaceAll(TextSpan.FromBounds(name.SpanStart, call.Span.End), text.Append(')').ToString());

        void Read(InvocationExpressionSyntax part)
        {
            var method = ((MemberAccessExpressionSyntax)part.Expression).Name;
            var types = method is GenericNameSyntax generic ? generic.TypeArgumentList.Arguments.ToArray() : [];
            var arguments = part.ArgumentList.Arguments.Select(static a => a.Expression).ToArray();
            switch (method.Identifier.ValueText)
            {
                case "RegisterServicesFromAssembly" or "RegisterServicesFromAssemblies":
                    foreach (var a in arguments)
                    {
                        AddModules(a);
                    }

                    break;
                case "RegisterServicesFromAssemblyContaining":
                    AddModule(types.FirstOrDefault() ?? (arguments.FirstOrDefault() as TypeOfExpressionSyntax)?.Type, part);
                    break;
                case "AddOpenBehavior" or "AddOpenStreamBehavior" or "AddBehavior" or "AddStreamBehavior":
                    if (BehaviorOf(types, arguments, arguments.FirstOrDefault(static a => a is MemberAccessExpressionSyntax)) is { } behavior)
                    {
                        behaviors.Add(behavior);
                        break;
                    }

                    goto default;
                case "AddOpenRequestPreProcessor" or "AddRequestPreProcessor" or "AddOpenRequestPostProcessor" or "AddRequestPostProcessor":
                    var last = types.LastOrDefault() ?? arguments.OfType<TypeOfExpressionSyntax>().LastOrDefault()?.Type;
                    if (last is not null && TypeIndex.LastName(last) is { } processor && index.Processors.Contains(processor.Identifier.ValueText)
                        && BehaviorOf(types, arguments, arguments.FirstOrDefault(static a => a is MemberAccessExpressionSyntax)) is { } added)
                    {
                        (method.Identifier.ValueText.Contains("Pre", StringComparison.Ordinal) ? pre : post).Add(added);
                        break;
                    }

                    goto default;
                default:
                    ToDo(part);
                    break;
            }
        }

        void ReadOption(string option, AssignmentExpressionSyntax assignment)
        {
            if (option is "LicenseKey" or "MediatorImplementationType")
            {
                file.Report(assignment, $"'{option}' was removed.");
            }
            else if (option == "Lifetime" && !assignment.Right.ToString().EndsWith("Singleton", StringComparison.Ordinal))
            {
                return; // The mediator is transient, and handlers are scoped by default.
            }
            else if (option is "NotificationPublisher" or "NotificationPublisherType")
            {
                file.Report(assignment, assignment.Right.ToString().Contains("ForeachAwaitPublisher", StringComparison.Ordinal)
                    ? "The strategy was removed, because it is the default here."
                    : "Each notification chooses its strategy. For handlers that ran at the same time write [NotificationStrategy(PublishStrategy.Parallel)] on the notification.");
            }
            else
            {
                ToDo(assignment);
            }
        }

        void ToDo(ExpressionSyntax step)
        {
            file.Report(step, $"'{step}' has no counterpart. It is a comment now.");
            other.Add("// TODO VeloMediator: " + string.Join(' ', step.ToString().Split((char[])['\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries)));
        }

        void AddModules(ExpressionSyntax assembly)
        {
            var found = ProjectsOf(assembly, 0)?.ToArray();
            if (found is null)
            {
                file.Report(assembly, $"It is not clear which project '{assembly}' means. All modules that this project can see were added; remove what does not belong here.");
                found = [.. VisibleProjects()];
            }

            modules.AddRange(found);
        }

        void AddModule(TypeSyntax? type, ExpressionSyntax part)
        {
            if (type is not null && ProjectOf(type) is { } project)
            {
                modules.Add(project);
            }
            else
            {
                AddModules(part);
            }
        }
    }

    /// <summary>The single calls and assignments of a lambda, also when they are written as one chain.</summary>
    private static IEnumerable<SyntaxNode> StepsOf(LambdaExpressionSyntax lambda, string parameter)
        => lambda.Block is { } block
            ? block.Statements.SelectMany(s => s is ExpressionStatementSyntax { Expression: var e } && IsOnParameter(e, parameter) ? Chain(e) : [s])
            : Chain(lambda.ExpressionBody!);

    private static bool IsOnParameter(ExpressionSyntax expression, string parameter) => expression switch
    {
        IdentifierNameSyntax n => n.Identifier.ValueText == parameter,
        MemberAccessExpressionSyntax m => IsOnParameter(m.Expression, parameter),
        InvocationExpressionSyntax i => IsOnParameter(i.Expression, parameter),
        AssignmentExpressionSyntax a => IsOnParameter(a.Left, parameter),
        _ => false,
    };

    private static IEnumerable<SyntaxNode> Chain(ExpressionSyntax expression)
        => expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax inner } } ? Chain(inner).Append(expression) : [expression];

    private string? BehaviorOf(TypeSyntax[] types, ExpressionSyntax[] arguments, ExpressionSyntax? lifetime)
    {
        // AddBehavior<IPipelineBehavior<A, B>, X>() and AddBehavior(typeof(IPipelineBehavior<,>), typeof(X<,>)): the last type is the behavior.
        var type = types.LastOrDefault() ?? arguments.OfType<TypeOfExpressionSyntax>().LastOrDefault()?.Type;
        return type is null ? null : $"AddBehavior(typeof({_edits.Apply(type.Span)}){(lifetime is null || lifetime.ToString().EndsWith("Transient", StringComparison.Ordinal) ? "" : $", {lifetime}")})";
    }

    /// <summary>services.AddTransient(typeof(IPipelineBehavior&lt;,&gt;), typeof(X&lt;,&gt;)) as a statement of its own.</summary>
    private IEnumerable<(ExpressionStatementSyntax Statement, string Behavior)> BehaviorsInContainer()
    {
        foreach (var statement in file.Root.DescendantNodes().OfType<ExpressionStatementSyntax>())
        {
            if (statement.Expression is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax or MemberAccessExpressionSyntax, Name: { Identifier.ValueText: "AddTransient" or "AddScoped" or "AddSingleton" } method }, ArgumentList.Arguments: var arguments })
            {
                continue;
            }

            TypeSyntax[] types = method is GenericNameSyntax g ? [.. g.TypeArgumentList.Arguments] : [.. arguments.Select(static a => a.Expression).OfType<TypeOfExpressionSyntax>().Select(static t => t.Type)];
            if (types.Length == 2 && TypeIndex.LastName(types[0]) is { Identifier.ValueText: "IPipelineBehavior" or "IStreamPipelineBehavior" } service && index.IsMediatR(file, service))
            {
                var lifetime = method.Identifier.ValueText == "AddTransient" ? "" : $", ServiceLifetime.{method.Identifier.ValueText[3..]}";
                yield return (statement, $"AddBehavior(typeof({_edits.Apply(types[1].Span)}){lifetime})");
            }
        }
    }

    private IEnumerable<Project>? ProjectsOf(ExpressionSyntax assembly, int depth)
    {
        switch (assembly)
        {
            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Assembly", Expression: TypeOfExpressionSyntax type }:
                return ProjectOf(type.Type) is { } project ? [project] : null;
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetExecutingAssembly" or "GetEntryAssembly" } }:
                return [file.Project];
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAssemblies" } }:
                return VisibleProjects();
            case MemberAccessExpressionSyntax { Expression: var owner } when owner is SimpleNameSyntax or MemberAccessExpressionSyntax:
                // A static property such as AssemblyReference.Assembly belongs to the project that declares the class.
                return Single(owner is SimpleNameSyntax n ? n.Identifier.ValueText : ((MemberAccessExpressionSyntax)owner).Name.Identifier.ValueText) is { } declared ? [declared] : null;
            case IdentifierNameSyntax variable when depth < 5 && file.Root.DescendantNodes().OfType<VariableDeclaratorSyntax>().FirstOrDefault(v => v.Identifier.ValueText == variable.Identifier.ValueText)?.Initializer is { } initializer:
                return ProjectsOf(initializer.Value, depth + 1);
            case ArrayCreationExpressionSyntax { Initializer.Expressions: var items }:
                return All(items);
            case ImplicitArrayCreationExpressionSyntax { Initializer.Expressions: var items }:
                return All(items);
            case CollectionExpressionSyntax collection when collection.Elements.All(static e => e is ExpressionElementSyntax):
                return All(collection.Elements.Cast<ExpressionElementSyntax>().Select(static e => e.Expression));
            default:
                return null;
        }

        IEnumerable<Project>? All(IEnumerable<ExpressionSyntax> items)
        {
            var found = items.Select(i => ProjectsOf(i, depth + 1)).ToArray();
            return found.Contains(null) ? null : found.SelectMany(static p => p!);
        }
    }

    private Project? ProjectOf(TypeSyntax type) => TypeIndex.LastName(type) is { } name ? Single(name.Identifier.ValueText) : null;

    /// <summary>The project that declares a type. If several do, the own one wins.</summary>
    private Project? Single(string type)
    {
        var found = index.ProjectsWith(type).ToArray();
        return found.Contains(file.Project) || (type == "Program" && found.Length == 0) ? file.Project : found.Length == 1 ? found[0] : null;
    }

    private List<Project> VisibleProjects()
    {
        List<Project> visible = [file.Project];
        for (var i = 0; i < visible.Count; i++)
        {
            visible.AddRange(projects.Where(p => visible[i].References.Contains(p.Name) && !visible.Contains(p)));
        }

        return visible;
    }

    private string ModuleName(Project project)
    {
        var own = file.Root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() ?? "";
        return own == project.Namespace || own.StartsWith(project.Namespace + ".", StringComparison.Ordinal) ? project.Module! : $"{project.Namespace}.{project.Module}";
    }
}
