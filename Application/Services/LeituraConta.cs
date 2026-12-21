using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Domain.Model;
using System.Linq.Expressions;

namespace ModeloBackEndAPI.Application.Services;

internal static class LeituraConta
{
    private static readonly Expression<Func<Conta, ContaDTO>> Projecao = conta => new ContaDTO
    {
        Id = conta.Id,
        Cnpj = conta.Cnpj,
        Agencia = conta.Agencia,
        Numero = conta.Numero,
        NomeCompleto = conta.NomeCompleto,
        LocalArquivo = conta.LocalArquivo,
        Saldo = conta.Saldo,
        DtInclusao = conta.DtInclusao,
        DtAlteracao = conta.DtAlteracao,
        Situacao = Enum.Parse<Situacao>(conta.Situacao),
        Relacionamento = Enum.Parse<Relacionamento>(conta.Relacionamento)
    };

    extension(IQueryable<Conta> contas)
    {
        public IQueryable<Conta> Visiveis(Guid titularId) =>
            contas.Where(conta => conta.TitularId == titularId && conta.DtExclusao == null);

        public async Task<List<ContaDTO>> ProjetarAsync(CancellationToken cancellationToken)
        {
            var registros = await contas.AsNoTracking().Select(Projecao).ToListAsync(cancellationToken);
            foreach (var conta in registros)
            {
                if (conta.LocalArquivo is not null)
                    conta.LocalArquivo = RetornaArquivo.Nome(conta.LocalArquivo);
            }
            return registros;
        }
    }

    public static bool Ativa(this Conta conta) =>
        conta.DtExclusao == null && conta.Situacao == nameof(Situacao.Ativa);
}
