# Third-party notices

VeloMediator contains no code copied from other projects.

The packages depend on `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Hosting.Abstractions` (MIT, Microsoft), which NuGet installs separately. `VeloMediator.Behaviors` also depends on `FluentValidation` (Apache-2.0), `Microsoft.Extensions.Caching.Abstractions` and `Microsoft.Extensions.Resilience` (both MIT, Microsoft); the last one brings `Polly` (BSD-3-Clause). `VeloMediator.EntityFrameworkCore` depends on `Microsoft.EntityFrameworkCore.Relational`, and `VeloMediator.AI` on `Microsoft.Extensions.AI.Abstractions` (both MIT, Microsoft).

The tool package `VeloMediator.Migration` contains unchanged binaries of `Microsoft.CodeAnalysis.Common` and `Microsoft.CodeAnalysis.CSharp` 5.0.0 (Roslyn), under the MIT License:

> Copyright (c) .NET Foundation and Contributors. All rights reserved.
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

Tools used only to build, test and measure are not part of the packages; they are listed with their licenses in [ADR 0008](docs/adr/0008-dependencies-and-licenses.md).
