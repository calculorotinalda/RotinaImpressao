<#
.SYNOPSIS
    Script oficial de compilação, testes, publicação Single-File e geração do instalador Inno Setup do RotinaImpressao.
.EXAMPLE
    .\build.ps1
    .\build.ps1 -Version "1.0.0" -Publisher "RotinaImpressao"
#>
[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [string]$Publisher = "RotinaImpressao",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $RootDir

function Write-Step([int]$Num, [string]$Text) {
    Write-Host ""
    Write-Host ("[{0:D2}/13] {1}" -f $Num, $Text) -ForegroundColor Cyan
}

function Write-Ok([string]$Text) {
    Write-Host "  [OK] $Text" -ForegroundColor Green
}

function Write-Warn([string]$Text) {
    Write-Host "  [AVISO] $Text" -ForegroundColor Yellow
}

function Write-Fail([string]$Text) {
    Write-Host "  [ERRO] $Text" -ForegroundColor Red
}

Write-Host "=================================================================" -ForegroundColor Blue
Write-Host "  RotinaImpressao — Build & Release Pipeline (v$Version)" -ForegroundColor White
Write-Host "  Controlo total. Impressao sem complicacoes." -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Blue

try {
    # 1. Verificar instalação do .NET SDK
    Write-Step 1 "A verificar instalação do .NET SDK..."
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) {
        throw ".NET SDK não encontrado no PATH. Instale o .NET 8 SDK ou superior."
    }
    $dotnetVersion = (& dotnet --version).Trim()
    Write-Ok ".NET SDK detetado: $dotnetVersion"

    # 2. Verificar existência da solução e recursos
    Write-Step 2 "A verificar solução e ícone personalizado..."
    $slnPath = Join-Path $RootDir "RotinaImpressao.sln"
    $appProj = Join-Path $RootDir "src\RotinaImpressao.App\RotinaImpressao.App.csproj"
    $iconPath = Join-Path $RootDir "Resources\RotinaImpressao.ico"
    $issPath = Join-Path $RootDir "Installer\RotinaImpressao.iss"

    if (-not (Test-Path $slnPath)) { throw "Solução não encontrada: $slnPath" }
    if (-not (Test-Path $appProj)) { throw "Projeto principal não encontrado: $appProj" }
    if (-not (Test-Path $iconPath)) { throw "Ícone ICO não encontrado: $iconPath" }
    if (-not (Test-Path $issPath)) { throw "Script Inno Setup não encontrado: $issPath" }
    Write-Ok "Solução, projeto principal, ícone ICO e script Inno Setup verificados."

    # 3. Restaurar pacotes NuGet
    Write-Step 3 "A restaurar pacotes NuGet..."
    & dotnet restore $slnPath -r win-x64
    if ($LASTEXITCODE -ne 0) { throw "Falha ao restaurar pacotes NuGet (código $LASTEXITCODE)." }
    Write-Ok "Pacotes NuGet restaurados."

    # 4. Compilar solução em Release
    Write-Step 4 "A compilar a solução em modo Release..."
    & dotnet build $slnPath -c Release --no-restore -p:Version=$Version
    if ($LASTEXITCODE -ne 0) { throw "Falha na compilação Release (código $LASTEXITCODE)." }
    Write-Ok "Compilação Release concluída sem erros."

    # 5. Executar testes automatizados
    Write-Step 5 "A executar testes automatizados..."
    if ($SkipTests) {
        Write-Warn "Testes ignorados via parâmetro -SkipTests."
    } else {
        $testProj = Join-Path $RootDir "tests\RotinaImpressao.Tests\RotinaImpressao.Tests.csproj"
        if (Test-Path $testProj) {
            & dotnet test $testProj -c Release --no-build --logger "console;verbosity=normal"
            if ($LASTEXITCODE -ne 0) { throw "Os testes automatizados falharam (código $LASTEXITCODE)." }
            Write-Ok "Todos os testes automatizados passaram."
        } else {
            Write-Warn "Nenhum projeto de testes encontrado."
        }
    }

    # 6, 7 & 8. Publicar executável Single File Self-Contained com ícone integrado
    Write-Step 6 "A publicar executável Single File (win-x64, Self-Contained)..."
    $publishDir = Join-Path $RootDir "publish\win-x64"
    if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
    New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

    Write-Step 7 "A incluir dependências nativas e recursos embebidos..."
    Write-Step 8 "A integrar ícone personalizado (Resources\RotinaImpressao.ico) no EXE..."

    & dotnet publish $appProj `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -p:ApplicationIcon="..\..\Resources\RotinaImpressao.ico" `
        -o $publishDir

    if ($LASTEXITCODE -ne 0) { throw "Falha no dotnet publish (código $LASTEXITCODE)." }

    $publishedExe = Join-Path $publishDir "RotinaImpressao.exe"
    if (-not (Test-Path $publishedExe)) {
        throw "Executável publicado não foi criado em: $publishedExe"
    }
    Write-Ok "Publicado com sucesso: $publishedExe ($([math]::Round((Get-Item $publishedExe).Length / 1MB, 2)) MB)"

    # 9. Gerar distribuição portátil
    Write-Step 9 "A gerar distribuição portátil em dist\Portable\RotinaImpressao.exe..."
    $portableDir = Join-Path $RootDir "dist\Portable"
    $installerOutDir = Join-Path $RootDir "dist\Installer"
    New-Item -ItemType Directory -Force -Path $portableDir | Out-Null
    New-Item -ItemType Directory -Force -Path $installerOutDir | Out-Null

    $portableExe = Join-Path $portableDir "RotinaImpressao.exe"
    Copy-Item -Path $publishedExe -Destination $portableExe -Force
    Write-Ok "Distribuição portátil criada: $portableExe"

    # 10. Preparar ficheiros do instalador
    Write-Step 10 "A preparar ficheiros para o instalador Windows..."
    $uiIndex = Join-Path $RootDir "UI\index.html"
    if (-not (Test-Path $uiIndex)) { throw "Interface UI\index.html em falta." }
    Write-Ok "Ficheiros do executável, ícone e UI validados para o instalador."

    # 11. Verificar existência do Inno Setup Compiler (ISCC)
    Write-Step 11 "A localizar Inno Setup Compiler (ISCC.exe)..."
    $isccCandidates = @(
        (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        "C:\Program Files (x86)\Inno Setup 5\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) }

    $isccPath = $isccCandidates | Select-Object -First 1
    if (-not $isccPath) {
        throw "Inno Setup Compiler (ISCC.exe) não encontrado. Instale o Inno Setup 6 (https://jrsoftware.org/isinfo.php)."
    }
    Write-Ok "Inno Setup encontrado: $isccPath"

    # 12. Compilar instalador Inno Setup
    Write-Step 12 "A compilar instalador RotinaImpressao_Setup.exe..."
    & $isccPath "/DMyAppVersion=$Version" "/DMyAppPublisher=$Publisher" $issPath
    if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar o instalador Inno Setup (código $LASTEXITCODE)." }
    Write-Ok "Compilação Inno Setup concluída."

    # 13. Verificar artefactos finais obrigatórios
    Write-Step 13 "A validar artefactos finais..."
    $setupExe = Join-Path $installerOutDir "RotinaImpressao_Setup.exe"

    $missing = @()
    if (-not (Test-Path $portableExe) -or ((Get-Item $portableExe).Length -lt 1024)) {
        $missing += $portableExe
    }
    if (-not (Test-Path $setupExe) -or ((Get-Item $setupExe).Length -lt 1024)) {
        $missing += $setupExe
    }

    if ($missing.Count -gt 0) {
        throw "Artefactos finais em falta ou inválidos: $($missing -join ', ')"
    }

    $portableMb = [math]::Round((Get-Item $portableExe).Length / 1MB, 2)
    $setupMb = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)

    Write-Host ""
    Write-Host "=================================================================" -ForegroundColor Green
    Write-Host "  COMPILAÇÃO CONCLUÍDA COM SUCESSO!" -ForegroundColor Green
    Write-Host "  Portátil  : $portableExe ($portableMb MB)" -ForegroundColor White
    Write-Host "  Instalador: $setupExe ($setupMb MB)" -ForegroundColor White
    Write-Host "=================================================================" -ForegroundColor Green
    exit 0
}
catch {
    Write-Host ""
    Write-Fail $_.Exception.Message
    Write-Host "=================================================================" -ForegroundColor Red
    Write-Host "  COMPILAÇÃO FALHOU — verifique o erro acima." -ForegroundColor Red
    Write-Host "=================================================================" -ForegroundColor Red
    exit 1
}
