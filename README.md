# Modelo API Backend com .NET 10

API REST para cadastro de usuários, gestão de contas, movimentações financeiras, saldos, extratos e anexos. O projeto usa ASP.NET Core, Entity Framework Core 10.0.15 e PostgreSQL 18 com Npgsql. As rotas são versionadas em `/api/v1` e `/api/v2`.

O histórico do projeto inclui a [versão .NET 9 com MySQL](https://github.com/Weiderson/ModeloBackEndAPI/tree/8cf081246bdbc0da7c62c307a50eaaac6f12c9da) e a [versão .NET 10 com SQL Server](https://github.com/Weiderson/ModeloBackEndAPI/tree/8c523dc607742c7cca0d01b3701b67c883612f23).

## Executar localmente

Instale o SDK do .NET 10 e abra o PowerShell na raiz do projeto. Gere uma chave JWT de desenvolvimento. Para rodar com persistência e testar movimentações, [inicie o PostgreSQL e aplique as migrações](#postgresql-no-docker-e-migrações) na mesma janela antes de executar `dotnet run`.

```powershell
$bytes = New-Object byte[] 32
$gerador = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try {
    $gerador.GetBytes($bytes)
    $env:Jwt__Key = [Convert]::ToBase64String($bytes)
} finally {
    $gerador.Dispose()
}
```

```powershell
dotnet run --launch-profile https
```

O perfil `https` disponibiliza a API em [https://localhost:7141](https://localhost:7141) e a documentação em [Swagger](https://localhost:7141/swagger). Se o certificado local ainda não for confiável, execute `dotnet dev-certs https --trust` e tente novamente.

Em desenvolvimento, a API usa InMemory quando `ConnectionStrings__DefaultConnection` está ausente. Os dados desse perfil somem ao reiniciar a aplicação e o endpoint de movimentações retorna `503`. Fora de desenvolvimento, configure a conexão com o PostgreSQL.

## Autenticação com JWT

O **JWT é o token que você recebe após o login**. Envie esse token nas chamadas seguintes para que a API identifique seu usuário. A chave `Jwt__Key` é usada pela API para assinar e validar os tokens e deve ficar no servidor.

### 1. Cadastre um usuário

Com a API rodando, abra outra janela do PowerShell. O cadastro público usa `POST /api/v1/Usuario` e recebe nome, e-mail e senha no corpo JSON. A senha precisa ter entre 12 e 128 caracteres. Os valores abaixo são exemplos para uso local.

```powershell
$api = 'https://localhost:7141'
$email = 'titular@exemplo.invalid'
$senha = 'Senha-De-Exemplo!42'
$cadastro = @{ nome = 'Titular de teste'; email = $email; senha = $senha } | ConvertTo-Json

Invoke-RestMethod "$api/api/v1/Usuario" -Method Post -ContentType 'application/json' -Body $cadastro
```

### 2. Faça login para receber o token

Envie e-mail e senha no corpo JSON para `POST /api/v1/Usuario/Login` ou `POST /api/v2/Usuario/Login`. A resposta contém a propriedade `token`.

```powershell
$credenciais = @{ email = $email; senha = $senha } | ConvertTo-Json
$login = Invoke-RestMethod "$api/api/v1/Usuario/Login" -Method Post -ContentType 'application/json' -Body $credenciais
```

### 3. Use o token nas chamadas protegidas

No cabeçalho HTTP `Authorization`, envie `Bearer`, um espaço e o token recebido. O exemplo consulta o usuário autenticado.

```powershell
$cabecalhos = @{ Authorization = "Bearer $($login.token)" }
Invoke-RestMethod "$api/api/v1/Usuario" -Headers $cabecalhos
```

O token vale por **1 hora**. A API confere a assinatura, o prazo de validade e se a sessão continua ativa. Um token ausente, inválido, vencido ou revogado resulta em `401`. Após trocar a senha, faça login novamente para receber outro token. A exclusão do usuário também revoga a sessão. As verificações de titularidade limitam o acesso às próprias contas, aos anexos e aos extratos.

### Chave e configuração em produção

- Forneça `Jwt__Key` pelo gerenciador de segredos ou pelo ambiente de execução. Use uma chave aleatória com pelo menos 32 bytes e mantenha-a fora do código e do repositório.
- `Jwt__Issuer` identifica quem emite o token e assume `ModeloBackEndAPI` por padrão. `Jwt__Audience` identifica para quem ele se destina e assume `ModeloBackEndAPI.Clients`.
- Se uma implantação usou a chave versionada anteriormente, gere uma chave nova. A rotação invalida os tokens assinados com a chave anterior.

## PostgreSQL no Docker e migrações

Inicie o Docker Desktop com contêineres Linux e gere a chave JWT da seção de execução local. O Compose inicia o PostgreSQL 18 em `127.0.0.1:15432` e guarda os dados em um volume. Na primeira execução, o script gera a senha do usuário `modelobackendapi` em `.env.postgresql`, um arquivo local ignorado pelo Git. Preserve esse arquivo junto com o volume para reutilizar o banco.

```powershell
.\Iniciar-PostgreSql.ps1
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet tool restore
dotnet ef database update --project ModeloBackEndAPI.csproj
```

Com as migrações aplicadas, execute `dotnet run --launch-profile https` na mesma janela. `docker compose --env-file .env.postgresql stop` para o contêiner e preserva o volume. Para outras instâncias, configure a conexão via `ConnectionStrings__DefaultConnection`. Instantes de inclusão, alteração e exclusão são armazenados em UTC.

A migração `IdempotenciaMovimentacoes` cria a tabela usada pelo cabeçalho `Idempotency-Key`. O contêiner inicia com um banco PostgreSQL novo. A migração de acesso gera o `PublicId` dos usuários existentes ao atualizar um banco PostgreSQL com o esquema inicial. Contas legadas precisam do vínculo com o titular verificado em `TitularId` para aparecer na API.

Para permitir chamadas de clientes web em outras origens, configure a lista `Cors:Origins`. A variável `Cors__Origins__0` define a primeira origem permitida.

## Contratos e regras das versões v1 e v2

- `PUT /api/v1/Usuario` recebe `nome`, `senhaAtual` e a nova `senha` em JSON. O campo `email` é opcional. Se enviado, deve corresponder ao usuário autenticado.
- As transferências debitam a conta de origem do titular autenticado.
- `POST /api/v1/Transacao` exige o parâmetro `Tipo` na query string. Omitir esse campo retorna `400`.
- Para poder reenviar uma movimentação após um timeout, envie um valor único no cabeçalho `Idempotency-Key`, como um UUID. Use até 128 caracteres ASCII visíveis, sem vírgulas. Ao reenviar a mesma ordem com a mesma chave, a API devolve `200` sem gravar outro lançamento. A mesma chave com uma ordem diferente retorna `409`. A chave é vinculada ao titular e só fica registrada quando a movimentação é concluída. Use uma nova chave para cada nova ordem.
- O Swagger em desenvolvimento exibe contratos OpenAPI 3.1 separados em `/swagger/v1/swagger.json` e `/swagger/v2/swagger.json`.
- O cadastro e a atualização de contas recebem `multipart/form-data` com CNPJ, agência, número, relacionamento e um arquivo JPEG ou PNG de até 5 MiB. A API define o saldo inicial e os campos de controle.
- Mantenha os anexos disponíveis para as instâncias que atendem a API. Em instalações com várias instâncias, use armazenamento compartilhado. Após uma falha de infraestrutura com resultado de gravação incerto, confira os anexos órfãos contra as referências no banco.
- As listagens de contas, transações e extratos aceitam `offset` e `limite`. O padrão é 50 itens e o máximo é 100.
- Listas vazias de contas e transações retornam `200` com `[]`. Se a conta existe e o período está vazio, o extrato retorna `200` com o saldo e sem lançamentos.
- IDs de conta menores que 1 retornam `400`. Um ID válido sem recurso acessível ao titular retorna `404`. Erros `400`, `404` e `409` das ações são retornados como `application/problem+json`.
- Depósitos simulados exigem PostgreSQL em desenvolvimento e `Transacoes__DepositosSimulados=true`. Depósitos em produção dependem de integração com a origem do crédito.
- A exclusão do usuário é lógica nas duas versões. Qualquer conta com saldo positivo ou negativo bloqueia a operação com `409`. Com todos os saldos zerados, o usuário e suas contas são arquivados, os anexos deixam de estar acessíveis e as transferências compartilhadas seguem no extrato da outra parte enquanto a conta dela estiver ativa.
- Na exclusão avulsa de conta, saldo diferente de zero retorna `409`. Com saldo zerado, a v1 marca a conta como excluída e a v2 faz a remoção física.

## Gravação com Unit of Work

O `IUnitOfWork` usa o mesmo `Contexto` do EF Core para salvar as alterações de contas, usuários e transações. Em uma transferência, o débito, o crédito e o registro da movimentação ficam na mesma transação do PostgreSQL. Se a operação falhar, as alterações daquela transferência são desfeitas.

## Testes

Sem os bancos de teste configurados, os quatro testes que precisam do PostgreSQL são ignorados.

```powershell
dotnet test tests/ModeloBackEndAPI.Tests/ModeloBackEndAPI.Tests.csproj
```

Para incluir os testes relacionais no contêiner, execute o script com `-BancosDeTeste`. Ele cria dois bancos descartáveis e configura `MODELOBACKENDAPI_TEST_POSTGRESQL` e `MODELOBACKENDAPI_TEST_LEGACY_POSTGRESQL` na sessão. A suíte verifica a migração de dados legados, o rollback de movimentações concorrentes e o reenvio de uma transferência sem duplicar o lançamento no extrato.

```powershell
.\Iniciar-PostgreSql.ps1 -BancosDeTeste
dotnet test tests/ModeloBackEndAPI.Tests/ModeloBackEndAPI.Tests.csproj -c Release
```

## Referências

- [Relatório de auditoria anterior às correções](Docs/auditoria-api.html)
- [Imagem oficial do PostgreSQL](https://hub.docker.com/_/postgres)
- [Provedor Npgsql para EF Core](https://www.npgsql.org/efcore/)
- [ReceitaWS](https://receitaws.com.br/), consultada pela API para obter o nome associado ao CNPJ.
- [Visual Studio](https://visualstudio.microsoft.com/pt-br/downloads/)

## Autor

**Weiderson Mendes Queiroz - Analista Desenvolvedor .NET**

- [LinkedIn](https://www.linkedin.com/in/weiderson)
- [E-mail](mailto:weidersn@protonmail.com)
