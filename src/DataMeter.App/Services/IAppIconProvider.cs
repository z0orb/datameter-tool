using System.Windows.Media;

namespace DataMeter.App.Services;

public interface IAppIconProvider
{
    ImageSource? GetIcon(string executablePath);
}
