# 构建与测试

需要 Windows x64 和 .NET 10 SDK。VeraCrypt 由使用者另行安装；自检使用模拟后端，不依赖真实 VeraCrypt 或容器。

    dotnet restore
    dotnet build -c Release
    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o artifacts/publish
    $report = Join-Path (Resolve-Path artifacts).Path 'self-test.txt'
    $exe = (Resolve-Path artifacts/publish/PrivateVault.exe).Path
    $test = Start-Process $exe -ArgumentList ('--self-test "' + $report + '"') -PassThru -Wait
    if ($test.ExitCode -ne 0) { throw 'Self-test failed' }

公开源码不含自定义 ICO。仅当有权分发资产时，才将自有 ICO 放在 Branding/privatevault.ico，再构建带图标的版本。未经授权的图标和渲染截图请留在本地。

源码提交不包含 artifacts、bin、obj 或 EXE。发布自包含文件前，核对实际运行时版本并随发布包提供匹配的运行时许可证和第三方声明。
