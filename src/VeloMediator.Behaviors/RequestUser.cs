using System.Runtime.CompilerServices;
using VeloMediator.Behaviors;

[assembly: TypeForwardedTo(typeof(AuditEntry))]
[assembly: TypeForwardedTo(typeof(AuditOutcome))]
[assembly: TypeForwardedTo(typeof(IAuditWriter))]
[assembly: TypeForwardedTo(typeof(IPermissionChecker))]
[assembly: TypeForwardedTo(typeof(IRequestUser))]
[assembly: TypeForwardedTo(typeof(PermissionResult))]
