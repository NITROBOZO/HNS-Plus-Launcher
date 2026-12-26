using WheelWizard.RrRooms;

namespace WheelWizard.Test.Features.RrRooms;

public class HnsUnavailableRwfcApiCallerTests
{
    [Fact]
    public async Task CallApiAsync_FailsWithoutExecutingTheRwfcRequest()
    {
        var caller = new HnsUnavailableRwfcApiCaller();
        var result = await caller.CallApiAsync(api => api.GetRoomStatusAsync());

        Assert.True(result.IsFailure);
        Assert.Equal(HnsUnavailableRwfcApiCaller.FailureMessage, result.Error.Message);
    }
}
