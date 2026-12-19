namespace DataMeter.App.Services;

public interface IUiDispatcher
{
    void Invoke(Action action);
}
