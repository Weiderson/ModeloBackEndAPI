using Microsoft.EntityFrameworkCore;
using ModeloBackEndAPI.Application.DTOs;
using ModeloBackEndAPI.Application.Enums;
using ModeloBackEndAPI.Domain.Model;
using System.Linq.Expressions;

namespace ModeloBackEndAPI.Application.Services;

internal static class LeituraConta
{
    extension(IQueryable<Conta> contas)
    {
        public IQueryable<Conta> Visiveis(Guid titularId) =>
            contas.Where(conta => conta.TitularId == titularId && conta.DtExclusao == null);

        public async Task<List<ContaDTO>> ProjetarAsync(CancellationToken cancellationToken)
        {
            Expression<Func<Conta, ContaDTO>> projecao = conta => new ContaDTO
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
            var registros = await contas.Select(projecao).ToListAsync(cancellationToken);
            foreach (var conta in registros)
                conta.LocalArquivo = conta.LocalArquivo is null ? null : RetornaArquivo.Nome(conta.LocalArquivo);
            return registros;
        }
    }

    public static bool Ativa(this Conta conta) => conta.DtExclusao == null && conta.Situacao == nameof(Situacao.Ativa);
}
