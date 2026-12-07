param([switch]$BancosDeTeste)

$ErrorActionPreference = 'Stop'
$arquivoAmbiente = Join-Path $PSScriptRoot '.env.postgresql'
$arquivoCompose = Join-Path $PSScriptRoot 'compose.yaml'

if (-not (Test-Path -LiteralPath $arquivoAmbiente)) {
    $bytes = New-Object byte[] 32
    $gerador = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $gerador.GetBytes($bytes)
        $senha = [Convert]::ToBase64String($bytes)
        Set-Content -LiteralPath $arquivoAmbiente -Value "POSTGRES_PASSWORD=$senha" -Encoding ASCII
    } finally {
        $gerador.Dispose()
    }
}

$entradaSenha = Get-Content -LiteralPath $arquivoAmbiente |
    Where-Object { $_ -match '^POSTGRES_PASSWORD=.+$' } | Select-Object -First 1
if (-not $entradaSenha) { throw 'Defina POSTGRES_PASSWORD no arquivo .env.postgresql.' }
$senha = $entradaSenha.Split('=', 2)[1]

$senhaAnterior = $env:POSTGRES_PASSWORD
$env:POSTGRES_PASSWORD = $senha
try {
    docker compose --env-file $arquivoAmbiente -f $arquivoCompose up -d --wait --wait-timeout 180
    if ($LASTEXITCODE -ne 0) { throw 'O PostgreSQL falhou ao iniciar. Consulte docker compose --env-file .env.postgresql logs postgres.' }

    if ($BancosDeTeste) {
        $bancoTeste = "modelobackendapi_teste_$([Guid]::NewGuid().ToString('N'))"
        $bancoLegado = "modelobackendapi_legado_$([Guid]::NewGuid().ToString('N'))"
        docker compose --env-file $arquivoAmbiente -f $arquivoCompose exec -T postgres psql -U modelobackendapi -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE $bancoTeste" -c "CREATE DATABASE $bancoLegado"
        if ($LASTEXITCODE -ne 0) { throw 'Falha ao preparar os bancos de teste no PostgreSQL.' }
    }
} finally {
    $env:POSTGRES_PASSWORD = $senhaAnterior
}

$conexao = [System.Data.Common.DbConnectionStringBuilder]::new()
$conexao.set_ConnectionString('Host=127.0.0.1;Port=15432;Username=modelobackendapi;Database=modelobackendapi')
$conexao['Password'] = $senha
$env:ConnectionStrings__DefaultConnection = $conexao.get_ConnectionString()

if ($BancosDeTeste) {
    $conexao['Database'] = $bancoTeste
    $env:MODELOBACKENDAPI_TEST_POSTGRESQL = $conexao.get_ConnectionString()
    $conexao['Database'] = $bancoLegado
    $env:MODELOBACKENDAPI_TEST_LEGACY_POSTGRESQL = $conexao.get_ConnectionString()
}
