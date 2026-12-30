#!/usr/bin/env bash
# Builds and runs the sample in an empty folder outside the repository, with the packages of a local feed and the given SDK.
set -euo pipefail
feed=$(cd "$1" && pwd); sdk=$2
root=$(cd "$(dirname "$0")/.." && pwd)
version=$(basename "$(ls "$feed"/VeloMediator.Abstractions.*.nupkg)" .nupkg); version=${version#VeloMediator.Abstractions.}
work=$(mktemp -d)
cp "$root"/samples/CoreSample/*.cs "$work"
cat >"$work/global.json" <<J
{ "sdk": { "version": "$sdk", "rollForward": "latestPatch" } }
J
cat >"$work/nuget.config" <<X
<configuration>
  <packageSources><clear /><add key="local" value="$feed" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="VeloMediator*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
X
cat >"$work/PackageCheck.csproj" <<X
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <VeloMediatorMessageMap>true</VeloMediatorMessageMap>
    <RestorePackagesPath>$work/packages</RestorePackagesPath>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="VeloMediator" Version="$version" />
    <PackageReference Include="VeloMediator.Testing" Version="$version" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0" />
  </ItemGroup>
</Project>
X
cd "$work"
dotnet --version
dotnet run
if grep -rq DirectSend obj --include='*.g.cs'; then echo "A debug build has interceptors"; exit 1; fi
dotnet run -c Release
grep -q '`PlaceOrder`' message-map.md && echo "The message map works"
grep -rq DirectSend obj/Release --include='*.g.cs' && echo "The interceptors work, and only in the release build"
# The migration tool: a MediatR application must print the same before and after it.
mkdir migrate && cp nuget.config "$root/build/migration/Program.cs" migrate
sed '/Include="VeloMediator.Testing"/d; s#Include="VeloMediator" Version="[^"]*"#Include="MediatR" Version="[12.5.0]"#' PackageCheck.csproj >migrate/Migrate.csproj
dotnet tool install VeloMediator.Migration --version "$version" --tool-path "$work/tools" --configfile nuget.config
(
  cd migrate && cp ../global.json . && dotnet run >"$work/before.txt"
  rm -r bin obj && git init -q && git add . && git -c user.name=check -c user.email=check@example.invalid commit -qm before
  "$work/tools/velomediator-migrate" --write
  dotnet run >"$work/after.txt"
  if grep -qE 'using MediatR|"MediatR"' ./*.cs ./*.csproj; then echo "MediatR is still used"; exit 1; fi
  [ -s "$work/before.txt" ] && diff "$work/before.txt" "$work/after.txt" && echo "The migration tool works"
)
rm -r migrate
# Every template must compile as it is.
export DOTNET_CLI_HOME="$work/home"
dotnet new install "$feed"/VeloMediator.Templates.*.nupkg >/dev/null
dotnet new velo-command -n ShipOrder --response int
dotnet new velo-command -n CancelOrder
dotnet new velo-query -n FindOrder --response 'string?'
dotnet new velo-notification -n OrderShipped --strategy Parallel
dotnet build
mkdir module && cp nuget.config global.json module && sed '/OutputType/s#<OutputType>Exe</OutputType>##' PackageCheck.csproj >module/Module.csproj
(cd module && dotnet new velo-module -n ShippingModule && dotnet build)
rm -r module
# The first program of the guide must work as it is printed there.
mkdir web && cp nuget.config global.json web
sed 's#Microsoft.NET.Sdk"#Microsoft.NET.Sdk.Web"#; /OutputType/s#<OutputType>Exe</OutputType>##; /Extensions.DependencyInjection/d' PackageCheck.csproj >web/Web.csproj
awk '/^```csharp/{on=1;next} /^```/{if(on)exit} on' "$root/docs/guide/getting-started.md" >web/Program.cs
(
  cd web && dotnet build
  ASPNETCORE_URLS=http://127.0.0.1:5188 dotnet bin/Debug/net10.0/Web.dll & server=$!
  trap 'kill $server' EXIT
  created=$(curl -s --retry 20 --retry-connrefused --retry-delay 1 -X POST http://127.0.0.1:5188/orders -H 'Content-Type: application/json' -d '{"product":"keyboard"}')
  [ "$created" = 1 ] && [ "$(curl -s http://127.0.0.1:5188/orders/1)" = keyboard ] && echo "The first program of the guide works"
)
rm -r web
# The ready-made behaviors and the HTTP answers, all together.
mkdir ready && cp nuget.config global.json "$root/build/ReadyMade.cs" ready
sed 's#Microsoft.NET.Sdk"#Microsoft.NET.Sdk.Web"#; /OutputType/s#<OutputType>Exe</OutputType>##; s#Include="VeloMediator.Testing"#Include="VeloMediator.Behaviors"#; s#Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0"#Include="Microsoft.Extensions.Caching.Hybrid" Version="10.0.0"#; /Include="VeloMediator"/p; s#Include="VeloMediator" #Include="VeloMediator.AspNetCore" #' PackageCheck.csproj >ready/Ready.csproj
(
  cd ready && dotnet build
  ASPNETCORE_URLS=http://127.0.0.1:5189 dotnet bin/Debug/net10.0/Ready.dll & server=$!
  trap 'kill $server' EXIT
  url=http://127.0.0.1:5189/orders
  answers="$(curl -s --retry 20 --retry-connrefused --retry-delay 1 $url) $(curl -s $url) $(curl -s -X POST "$url?product=pen") $(curl -s $url)"
  codes="$(curl -s -o /dev/null -w '%{http_code}' -X POST "$url?product=%20") $(curl -s -o /dev/null -w '%{http_code}' -X DELETE $url/1)"
  # A retry, the cache, a command, a new read; then a validation failure and a refused command.
  [ "$answers" = "200 200 1 301" ] && [ "$codes" = "400 401" ] && echo "The ready-made behaviors work" || { echo "Got: $answers / $codes"; exit 1; }
)
rm -r ready
# Transactions, the outbox and idempotency. This needs a PostgreSQL server, given in VELOMEDIATOR_TEST_POSTGRESQL.
mkdir outbox && cp nuget.config global.json "$root"/samples/OutboxSample/*.cs outbox
sed 's#Include="VeloMediator.Testing"#Include="VeloMediator.EntityFrameworkCore"#; s#Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0"#Include="Microsoft.Extensions.Hosting" Version="10.0.0"#; /Extensions.Hosting/a <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="10.0.0" />' PackageCheck.csproj >outbox/Outbox.csproj
(
  cd outbox && dotnet build
  if [ -z "${VELOMEDIATOR_TEST_POSTGRESQL:-}" ]; then echo "NOT CHECKED: the outbox sample was only compiled, because there is no PostgreSQL"; exit 0; fi
  output=$(dotnet bin/Debug/net10.0/Outbox.dll "$VELOMEDIATOR_TEST_POSTGRESQL;Database=outbox_sample")
  grep -q "In the database: 1 payment, 1 line of history, 1 message" <<<"$output" && echo "The outbox sample works" || { echo "$output"; exit 1; }
)
rm -r outbox
# The form of stored messages: the build writes the file, accepts it, and reports a change that breaks it.
mkdir stored && cp nuget.config global.json stored && sed '/OutputType/s#<OutputType>Exe</OutputType>##' PackageCheck.csproj >stored/Stored.csproj
(
  cd stored
  message() { echo "using VeloMediator; [MediatorModule] public sealed partial class Module; [MessageName(\"a.v1\")] public sealed record A($1) : IOutboxMessage; internal sealed class H : INotificationHandler<A> { public ValueTask Handle(A n, CancellationToken c) => default; }" >A.cs; }
  message "int X" && dotnet build -p:VeloMediatorUpdateStoredMessages=true
  grep -q '^  X: int$' stored-messages.txt && dotnet build
  message "int X, int? Y"
  if output=$(dotnet build 2>&1); then echo "VMED039 was not reported"; exit 1; fi
  grep -q VMED039 <<<"$output" && dotnet build -p:VeloMediatorUpdateStoredMessages=true && grep -q '^  Y: int?$' stored-messages.txt && dotnet build
  message "string X, int? Y"
  if output=$(dotnet build 2>&1); then echo "VMED038 was not reported"; exit 1; fi
  grep -q VMED038 <<<"$output" && echo "The check of stored messages works"
)
rm -r stored
# Queries as tools for an AI model.
mkdir ai && cp nuget.config global.json "$root/build/Tools.cs" ai
sed 's#Include="VeloMediator.Testing"#Include="VeloMediator.AI"#; /Extensions.DependencyInjection/a <PackageReference Include="Microsoft.Extensions.AI" Version="10.0.0" /><PackageReference Include="VeloMediator.Behaviors" Version="'"$version"'" />' PackageCheck.csproj >ai/Tools.csproj
(cd ai && dotnet build && [ "$(dotnet bin/Debug/net10.0/Tools.dll)" = '{"id":7,"product":"keyboard"}' ] && echo "The tools for AI models work")
rm -r ai
# Modules that were built with 1.0.0 and are not built again must run with these packages (ADR 0029).
mkdir older && cp global.json older && cp -r "$root"/samples/ModularSample/{Kernel,Catalog,Orders,Billing} older
rm -rf older/*/{bin,obj}
cat >older/Directory.Build.props <<X
<Project>
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
    <RestoreConfigFile>$work/older/nuget.config</RestoreConfigFile><RestorePackagesPath>$work/older/packages</RestorePackagesPath>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="VeloMediator" Version="[1.0.0]" /></ItemGroup>
</Project>
X
echo '<configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>' >older/nuget.config
(cd older && dotnet build Billing -c Release -o "$work/older/out")
mkdir newer && cp nuget.config global.json "$root/samples/ModularSample/App/Program.cs" newer
references=$(for m in Kernel Catalog Orders Billing; do printf '<Reference Include="%s" />' "$work/older/out/$m.dll"; done)
sed 's#<PackageReference Include="VeloMediator.Testing"[^>]*>#'"$references"'#' PackageCheck.csproj >newer/Newer.csproj
(cd newer && dotnet run && dotnet run -c Release && echo "Modules built with 1.0.0 run with $version")
rm -r older newer
# The analyzer must be in the package too.
echo 'public sealed record Lost : VeloMediator.IQuery<int>;' >Lost.cs
if output=$(dotnet build 2>&1); then echo "VMED001 was not reported"; exit 1; fi
grep -q VMED001 <<<"$output" && echo "The analyzer works"
