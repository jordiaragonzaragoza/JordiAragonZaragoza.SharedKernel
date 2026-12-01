namespace JordiAragonZaragoza.SharedKernel.Application.Contracts.Interfaces
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Ardalis.Result;

    public interface IRequestReactorFailureService<TRequest>
        where TRequest : notnull
    {
        Task<TResponse> ExecuteWithReactorFailureHandlingAsync<TResponse>(
            TRequest request,
            Func<CancellationToken, Task<TResponse>> next,
            CancellationToken cancellationToken = default)
            where TResponse : IResult;
    }
}