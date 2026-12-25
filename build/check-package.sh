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
# The analyzer must be in the package too.
echo 'public sealed record Lost : VeloMediator.IQuery<int>;' >Lost.cs
if output=$(dotnet build 2>&1); then echo "VMED001 was not reported"; exit 1; fi
grep -q VMED001 <<<"$output" && echo "The analyzer works"
