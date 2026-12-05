using System.Collections.ObjectModel;
using System.Windows.Input;
using WpfClient.Models;
using WpfClient.Services;

namespace WpfClient.ViewModels;

public sealed partial class MainViewModel
{
    private readonly ObservableCollection<UserItem> _serverUsers = [];

    private bool _usersAvailable;

    private string? _usersLoadError;

    private bool _isUserSaving;

    private UserItem? _selectedUser;

    private bool _isUserEditorOpen;

    private bool _isEditingUser;

    private string? _userEditorError;

    private string _userLogin = string.Empty;

    private string _userFullName = string.Empty;

    private string _userRoleName = "Viewer";

    private string _userPassword = string.Empty;

    private bool _userIsActive = true;

    private bool _userTelegramAllowed;

    private string _userTelegramUserId = string.Empty;

    public ObservableCollection<UserItem> Users => IsMockMode ? TestUsers : _serverUsers;

    public bool IsUserManagementAvailable => IsMockMode || _usersAvailable;

    public bool IsUserEditorEnabled => !_isUserSaving;

    public bool IsEditingUser => _isEditingUser;

    public ICommand BeginAddUserCommand { get; }

    public ICommand BeginEditUserCommand { get; }

    public ICommand SaveUserCommand { get; }

    public ICommand ChangeUserPasswordCommand { get; }

    public ICommand CancelUserEditCommand { get; }

    public UserItem? SelectedUser
    {
        get => _selectedUser;
        set
        {
            if (_selectedUser == value)
            {
                return;
            }

            if (IsUserEditorOpen)
            {
                CloseUserEditor();
            }

            _selectedUser = value;
            OnPropertyChanged();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsUserEditorOpen
    {
        get => _isUserEditorOpen;
        private set
        {
            if (_isUserEditorOpen == value)
            {
                return;
            }

            _isUserEditorOpen = value;
            OnPropertyChanged();
        }
    }

    public string UserEditorTitle => _isEditingUser ? T["UserEditorEdit"] : T["UserEditorNew"];

    public string? UserEditorError
    {
        get => _userEditorError;
        private set
        {
            if (_userEditorError == value)
            {
                return;
            }

            _userEditorError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasUserEditorError));
        }
    }

    public string UserLogin
    {
        get => _userLogin;
        set
        {
            if (_userLogin == value)
            {
                return;
            }

            _userLogin = value;
            OnPropertyChanged();
        }
    }

    public string UserFullName
    {
        get => _userFullName;
        set
        {
            if (_userFullName == value)
            {
                return;
            }

            _userFullName = value;
            OnPropertyChanged();
        }
    }

    public string UserRoleName
    {
        get => _userRoleName;
        set
        {
            if (_userRoleName == value)
            {
                return;
            }

            _userRoleName = value;
            OnPropertyChanged();
        }
    }

    public string UserPassword
    {
        get => _userPassword;
        set
        {
            if (_userPassword == value)
            {
                return;
            }

            _userPassword = value;
            OnPropertyChanged();
        }
    }

    public bool UserIsActive
    {
        get => _userIsActive;
        set
        {
            if (_userIsActive == value)
            {
                return;
            }

            _userIsActive = value;
            OnPropertyChanged();
        }
    }

    public bool UserTelegramAllowed
    {
        get => _userTelegramAllowed;
        set
        {
            if (_userTelegramAllowed == value)
            {
                return;
            }

            _userTelegramAllowed = value;
            OnPropertyChanged();
        }
    }

    public string UserTelegramUserId
    {
        get => _userTelegramUserId;
        set
        {
            if (_userTelegramUserId == value)
            {
                return;
            }

            _userTelegramUserId = value;
            OnPropertyChanged();
        }
    }

    public string UsersUnavailableText => _usersLoadError ?? T["UsersApiUnavailable"];

    private async Task LoadUsersAsync(IManagementApiClient api, int session)
    {
        try
        {
            var users = await api.GetUsersAsync();
            if (session != _sessionVersion) return;
            int? selectedId = SelectedUser?.Id;
            ReplaceCollection(_serverUsers, users.Select(u => new UserItem(u.Login, u.FullName, u.Role, "")
            { Id = u.Id, IsActive = u.IsActive, TelegramAllowed = u.TelegramAllowed, TelegramUserId = u.TelegramUserId }));
            SelectedUser = _serverUsers.FirstOrDefault(u => u.Id == selectedId) ?? _serverUsers.FirstOrDefault();
            _usersAvailable = true;
            _usersLoadError = null;
        }
        catch (Exception ex)
        {
            if (session != _sessionVersion) return;
            _serverUsers.Clear();
            SelectedUser = null;
            _usersAvailable = false;
            _usersLoadError = T["UsersApiUnavailable"] + " " + ex.Message;
        }
        NotifyManagement();
    }

    private async Task SaveUserAsync()
    {
        if (!CanManageUsers || _isUserSaving) return;
        if (IsMockMode) { SaveUserLocally(); return; }
        if (!ValidateUserForm(out long? telegramId) || _apiClient is not IManagementApiClient api) return;
        int session = _sessionVersion;
        _isUserSaving = true;
        NotifyManagement();
        try
        {
            UserAccount user = _isEditingUser && SelectedUser is not null
                ? await api.UpdateUserAsync(SelectedUser.Id, new(UserLogin.Trim(), UserFullName.Trim(), UserRoleName, UserIsActive, UserTelegramAllowed, telegramId))
                : await api.CreateUserAsync(new(UserLogin.Trim(), UserFullName.Trim(), UserRoleName, UserIsActive, UserTelegramAllowed, telegramId, UserPassword));
            if (session != _sessionVersion) return;
            CloseUserEditor();
            if (user.Id == _currentUserId)
            {
                SignOut();
                LoginError = T["AccountChangedSignIn"];
                return;
            }
            await LoadUsersAsync(api, session);
            SelectedUser = Users.FirstOrDefault(u => u.Id == user.Id);
        }
        catch (Exception ex) { if (session == _sessionVersion) UserEditorError = ex.Message; }
        finally { _isUserSaving = false; NotifyManagement(); }
    }

    private async Task ChangeUserPasswordAsync()
    {
        if (!CanManageUsers || !_isEditingUser || SelectedUser is null || string.IsNullOrWhiteSpace(UserPassword)) return;
        if (IsMockMode) { SelectedUser.Password = UserPassword; UserPassword = ""; return; }
        if (_apiClient is not IManagementApiClient api) return;
        int session = _sessionVersion;
        int id = SelectedUser.Id;
        _isUserSaving = true;
        NotifyManagement();
        try
        {
            await api.ChangeUserPasswordAsync(id, UserPassword);
            if (session != _sessionVersion) return;
            UserPassword = "";
            if (id == _currentUserId) { SignOut(); LoginError = T["AccountChangedSignIn"]; }
        }
        catch (Exception ex) { if (session == _sessionVersion) UserEditorError = ex.Message; }
        finally { _isUserSaving = false; NotifyManagement(); }
    }

    private void BeginAddUser()
    {
        _isEditingUser = false;
        UserLogin = string.Empty;
        UserFullName = string.Empty;
        UserRoleName = "Viewer";
        UserPassword = string.Empty;
        UserIsActive = true;
        UserTelegramAllowed = false;
        UserTelegramUserId = string.Empty;
        UserEditorError = null;
        IsUserEditorOpen = true;
        OnPropertyChanged(nameof(IsEditingUser));
        OnPropertyChanged(nameof(UserEditorTitle));
    }

    private void BeginEditUser()
    {
        if (SelectedUser is null)
        {
            UserEditorError = T["UserToEditRequired"];
            return;
        }

        _isEditingUser = true;
        UserLogin = SelectedUser.Login;
        UserFullName = SelectedUser.FullName;
        UserRoleName = SelectedUser.RoleName;
        UserPassword = IsMockMode ? SelectedUser.Password : string.Empty;
        UserIsActive = SelectedUser.IsActive;
        UserTelegramAllowed = SelectedUser.TelegramAllowed;
        UserTelegramUserId = SelectedUser.TelegramUserId?.ToString() ?? string.Empty;
        UserEditorError = null;
        IsUserEditorOpen = true;
        OnPropertyChanged(nameof(IsEditingUser));
        OnPropertyChanged(nameof(UserEditorTitle));
    }

    private void SaveUserLocally()
    {
        if (!CanManageUsers) return;
        if (!ValidateUserForm(out long? telegramUserId))
        {
            return;
        }

        if (_isEditingUser && SelectedUser is not null)
        {
            SelectedUser.Login = UserLogin.Trim();
            SelectedUser.FullName = UserFullName.Trim();
            SelectedUser.RoleName = UserRoleName;
            SelectedUser.Password = UserPassword;
            SelectedUser.IsActive = UserIsActive;
            SelectedUser.TelegramAllowed = UserTelegramAllowed;
            SelectedUser.TelegramUserId = telegramUserId;

            if (SelectedUser == SelectedLoginUser)
            {
                CurrentUserName = SelectedUser.FullName;
                CurrentRoleName = SelectedUser.RoleName;
            }
        }
        else
        {
            UserItem user = new(UserLogin.Trim(), UserFullName.Trim(), UserRoleName, UserPassword)
            {
                IsActive = UserIsActive,
                TelegramAllowed = UserTelegramAllowed,
                TelegramUserId = telegramUserId
            };

            TestUsers.Add(user);
            SelectedUser = user;
        }

        CloseUserEditor();
    }

    private bool ValidateUserForm(out long? telegramUserId)
    {
        telegramUserId = null;

        if (string.IsNullOrWhiteSpace(UserLogin))
        {
            UserEditorError = T["UserLoginRequired"];
            return false;
        }

        if (Users.Any(user => (!_isEditingUser || user != SelectedUser) && string.Equals(user.Login, UserLogin.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            UserEditorError = T["UserLoginTaken"];
            return false;
        }

        if (string.IsNullOrWhiteSpace(UserFullName))
        {
            UserEditorError = T["UserNameRequired"];
            return false;
        }

        if (!RoleOptions.Contains(UserRoleName))
        {
            UserEditorError = T["UserRoleInvalid"];
            return false;
        }

        if ((!_isEditingUser || IsMockMode) && string.IsNullOrWhiteSpace(UserPassword))
        {
            UserEditorError = T["UserPasswordRequired"];
            return false;
        }

        if (UserTelegramAllowed && string.IsNullOrWhiteSpace(UserTelegramUserId))
        {
            UserEditorError = T["TelegramIdRequired"];
            return false;
        }

        if (!string.IsNullOrWhiteSpace(UserTelegramUserId))
        {
            if (!long.TryParse(UserTelegramUserId.Trim(), out long parsedTelegramUserId) || parsedTelegramUserId <= 0)
            {
                UserEditorError = T["TelegramIdPositive"];
                return false;
            }

            if (Users.Any(user => (!_isEditingUser || user != SelectedUser) && user.TelegramUserId == parsedTelegramUserId))
            {
                UserEditorError = T["TelegramIdTaken"];
                return false;
            }

            telegramUserId = parsedTelegramUserId;
        }

        UserEditorError = null;
        return true;
    }

    private void CloseUserEditor()
    {
        UserEditorError = null;
        IsUserEditorOpen = false;
        UserPassword = string.Empty;
    }
}
