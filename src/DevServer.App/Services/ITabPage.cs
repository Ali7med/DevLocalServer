namespace DevServer.App.Services;

/// <summary>
/// A page that is one of several under one entry of the menu. It is made once and shown again as it was left: who looks
/// into another tab for a moment has not finished with this one.
/// </summary>
/// <remarks>It hears that it is on the screen again, and then reads what may have changed meanwhile.</remarks>
public interface ITabPage;
