param([switch]$BancosDeTeste)

$ErrorActionPreference = 'Stop'

$arquivoAmbienteSql = Join-Path $PSScriptRoot '.env.sqlserver'
$arquivoComposeSql = Join-Path $PSScriptRoot 'compose.yaml'

if (-not (Test-Path -LiteralPath $arquivoAmbienteSql)) {
    $bytesSenhaSql = New-Object byte[] 32
    $geradorSenhaSql = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $geradorSenhaSql.GetBytes($bytesSenhaSql)
        $senhaSql = 'Aa1!' + [Convert]::ToBase64String($bytesSenhaSql)
        Set-Content -LiteralPath $arquivoAmbienteSql -Value "MSSQL_SA_PASSWORD=$senhaSql" -Encoding ASCII
    } finally {
        $geradorSenhaSql.Dispose()
    }
}

$entradaSenhaSql = Get-Content -LiteralPath $arquivoAmbienteSql |
    Where-Object { $_ -match '^MSSQL_SA_PASSWORD=.+$' } | Select-Object -First 1
if (-not $entradaSenhaSql) { throw 'Defina MSSQL_SA_PASSWORD no arquivo .env.sqlserver.' }
$senhaSql = $entradaSenhaSql.Split('=', 2)[1]

$bancoApi = 'ModeloBackEndAPI'
$bancosSql = @($bancoApi)
if ($BancosDeTeste) {
    $bancoTeste = "ModeloBackEndAPI_Test_$([Guid]::NewGuid().ToString('N'))"
    $bancoLegado = "ModeloBackEndAPI_Legado_$([Guid]::NewGuid().ToString('N'))"
    $bancosSql += $bancoTeste, $bancoLegado
}

$senhaSqlAnterior = $env:MSSQL_SA_PASSWORD
$env:MSSQL_SA_PASSWORD = $senhaSql
try {
    docker compose --env-file $arquivoAmbienteSql -f $arquivoComposeSql up -d --wait --wait-timeout 180
    if ($LASTEXITCODE -ne 0) { throw 'O SQL Server falhou ao iniciar. Consulte docker compose --env-file .env.sqlserver logs sqlserver.' }

    $criarBancosSql = foreach ($bancoSql in $bancosSql) {
        "IF DB_ID(N'$bancoSql') IS NULL EXEC(N'CREATE DATABASE [$bancoSql]');"
        'GO'
    }
    $criarBancosSql | docker compose --env-file $arquivoAmbienteSql -f $arquivoComposeSql exec -T sqlserver sh -c 'SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -S localhost -d master -U sa -C -b'
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao preparar os bancos locais no SQL Server.' }
} finally {
    $env:MSSQL_SA_PASSWORD = $senhaSqlAnterior
}

$conexaoSql = [System.Data.Common.DbConnectionStringBuilder]::new()
$conexaoSql.set_ConnectionString('Server=127.0.0.1,14333;User ID=sa;Encrypt=True;TrustServerCertificate=True')
$conexaoSql['Password'] = $senhaSql
$conexaoSql['Database'] = $bancoApi
$env:ConnectionStrings__DefaultConnection = $conexaoSql.get_ConnectionString()

if ($BancosDeTeste) {
    $conexaoSql['Database'] = $bancoTeste
    $env:MODELOBACKENDAPI_TEST_SQLSERVER = $conexaoSql.get_ConnectionString()
    $conexaoSql['Database'] = $bancoLegado
    $env:MODELOBACKENDAPI_TEST_LEGACY_SQLSERVER = $conexaoSql.get_ConnectionString()
}
