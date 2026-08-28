namespace RocketAgent.Core.Tests.Fakes;

internal static class Scenarios
{
    public const string ChannelId = "room-chan-1";

    /// <summary>
    /// A tick that touches every endpoint the watcher uses: <c>rooms.get</c>, both delta
    /// chains of one changed room, and one page of the backwards walk.
    /// </summary>
    public static TestWorld BusyWatcherTick()
    {
        var world = new TestWorld();

        world.AddRoom(
            ChannelId,
            RoomKind.Channel,
            RoomDepth.Full,
            RoomAttention.Mentions,
            syncedFrom: TestWorld.Now.AddDays(-2));

        world.Fake.RoomsGet = ServerJson.RoomsGet(
            ServerJson.Room(ChannelId, "c", TestWorld.Now.AddSeconds(-30), "chan-1", "Канал один"));

        world.Fake.Updated = ServerJson.SyncPage(
            updated: [ServerJson.Message("msg-new", ChannelId, TestWorld.Now.AddSeconds(-40))]);

        world.Fake.Deleted = ServerJson.SyncPage(
            deleted: [ServerJson.Deleted("msg-gone", TestWorld.Now.AddMinutes(-2))]);

        world.Fake.History = (roomId, _) =>
            ServerJson.HistoryPage(ServerJson.Message("msg-old", roomId, TestWorld.Now.AddDays(-3)));

        return world;
    }
}
