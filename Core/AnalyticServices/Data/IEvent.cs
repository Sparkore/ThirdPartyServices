namespace Core.AnalyticServices.Data {
    public interface IEvent { }

    /// <summary>An event made for AppsFlyer (e.g. <c>af_level_start</c>): the other trackers never send it.</summary>
    public interface IAppsflyerEvent : IEvent { }
}