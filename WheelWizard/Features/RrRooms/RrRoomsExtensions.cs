using System.Linq.Expressions;
using WheelWizard.Shared;
using WheelWizard.Shared.Services;

namespace WheelWizard.RrRooms;

public static class RrRoomsExtensions
{
    public static IServiceCollection AddRrRooms(this IServiceCollection services)
    {
        services.AddSingleton<IApiCaller<IRwfcApi>, HnsUnavailableRwfcApiCaller>();
        services.AddSingleton<IRrRoomsSingletonService, RrRoomsSingletonService>();
        services.AddSingleton<IRrLeaderboardSingletonService, RrLeaderboardSingletonService>();
        services.AddSingleton<IRrBadgeSingletonService, RrBadgeSingletonService>();

        services.AddSingleton<LiveRoomsService>();
        services.AddSingleton<IRoomPresence, RoomPresence>();

        return services;
    }
}

public sealed class HnsUnavailableRwfcApiCaller : IApiCaller<IRwfcApi>
{
    public const string FailureMessage =
        "HNS Plus does not have an HNS-compatible online stats service yet. No player data was sent to RWFC.";

    public Task<OperationResult<TResult>> CallApiAsync<TResult>(Expression<Func<IRwfcApi, Task<TResult>>> apiCall) =>
        Task.FromResult<OperationResult<TResult>>(OperationError.Fail(FailureMessage));
}
