# Stage 0 prototypes

Throwaway code that answers the questions in `docs/adr`. It is not the library.

| Project | Shows |
|---|---|
| `Core`, `Generator` | A minimal runtime and incremental generator |
| `Shared`, `Orders`, `Billing` | Behaviors and two modules with internal handlers and an internal message |
| `HostA`, `HostB` | Two hosts with different compositions; both publish with native AOT |
| `Checks` | Generator diagnostics and incremental caching |
| `Bench`, `MediatorSingleton`, `MediatorScoped` | BenchmarkDotNet comparison |
| `Cold` | Process start to first response |

```bash
dotnet run --project HostA
dotnet publish HostA -c Release -r linux-x64 && ./HostA/bin/Release/net10.0/linux-x64/publish/Proto.HostA
dotnet run --project Checks
(cd Bench && dotnet run -c Release -- --filter '*')
./Cold/run.sh /tmp/cold 15
```
