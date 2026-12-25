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
    <VeloMediatorInterceptors>true</VeloMediatorInterceptors><VeloMediatorMessageMap>true</VeloMediatorMessageMap>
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
grep -q '`PlaceOrder`' message-map.md && echo "The message map works"
grep -rq DirectSend obj --include='*.g.cs' && echo "The interceptors work"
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
# The analyzer must be in the package too.
echo 'public sealed record Lost : VeloMediator.IQuery<int>;' >Lost.cs
if output=$(dotnet build 2>&1); then echo "VMED001 was not reported"; exit 1; fi
grep -q VMED001 <<<"$output" && echo "The analyzer works"
