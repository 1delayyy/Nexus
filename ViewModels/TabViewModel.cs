namespace Nexus.ViewModels;

/// <summary>One tab in a game's launcher-page news panel (Events / Notices / News / …).</summary>
public class TabViewModel : ViewModelBase
{
    public TabViewModel(string name, Action select)
    {
        Name = name;
        SelectCommand = new RelayCommand(select);
    }

    public string Name { get; }
    public RelayCommand SelectCommand { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }
}
