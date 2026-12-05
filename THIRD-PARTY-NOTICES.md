# Third-party notices

## Meerkat

Parts of this repository are derived from Meerkat (https://github.com/dominique-boerner/meerkat), including its
Linux draft (https://github.com/nschmidt34/meerkat, branch `pr/10-machine-menu-entries-v2`):

- `.github/workflows/release.yml`: the release workflow of Meerkat's plugin template, with the path of the
  project changed
- `Meerkat.Plugins.WakeOnLan/Programs/LinuxSpawn.cs`: adapted from
  `src/Meerkat.Widgets.Server/Programs/LinuxSpawn.cs`.
- `Meerkat.Plugins.WakeOnLan/Programs/ProgramRunner.cs` and the expansion of `~` in `ProgramCommand.cs`: parts
  adapted from `src/Meerkat.Widgets.Server/Programs/ProgramLauncher.cs`.
- `tests/Meerkat.Plugins.WakeOnLan.Tests/Headless.cs`: adapted from
  `linux/tests/Meerkat.Linux.Views.ServerServices.Tests/Headless.cs`.
- `.editorconfig`: taken from Meerkat, with the line ending changed.

Meerkat is under the MIT licence:

```
MIT License

Copyright (c) 2026 Meerkat contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## NuGet packages

None of their code is part of this repository; the build downloads them. The plugin is built against the first
three, which Meerkat brings; the others are used by the tests only.

| Package | Version | Licence | Copyright holder |
|---|---|---|---|
| DominiqueBoerner.Meerkat.Abstractions, DominiqueBoerner.Meerkat.Ssh | 2.0.0 | MIT | Meerkat contributors |
| Avalonia | 12.2.1 | MIT | The AvaloniaUI Project |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | .NET Foundation and Contributors |
| Avalonia.Headless, Avalonia.Skia | 12.2.1 | MIT | The AvaloniaUI Project |
| Microsoft.Extensions.DependencyInjection | 10.0.15 | MIT | Microsoft |
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT | Microsoft |
| xunit | 2.9.3 | Apache-2.0 | .NET Foundation |
| xunit.runner.visualstudio | 4.0.1 | Apache-2.0 | .NET Foundation |
