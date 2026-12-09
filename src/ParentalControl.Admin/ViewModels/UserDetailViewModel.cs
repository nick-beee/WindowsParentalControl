using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParentalControl.Core.Data;
using ParentalControl.Core;
using ParentalControl.Core.Models;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Services;

namespace ParentalControl.Admin.ViewModels;

public partial class DayScheduleRow : ObservableObject
{
    public DayOfWeek DayOfWeek { get; set; }
    public string DayName => DayOfWeek switch
    {
        DayOfWeek.Monday => "Monday",
        DayOfWeek.Tuesday => "Tuesday",
        DayOfWeek.Wednesday => "Wednesday",
        DayOfWeek.Thursday => "Thursday",
        DayOfWeek.Friday => "Friday",
        DayOfWeek.Saturday => "Saturday",
        DayOfWeek.Sunday => "Sunday",
        _ => DayOfWeek.ToString()
    };

    [ObservableProperty]
    private bool _isCustom;

    [ObservableProperty]
    private int _dailyMinutes = 120;

    [ObservableProperty]
    private string _scheduleStart = "08:00";

    [ObservableProperty]
    private string _scheduleEnd = "22:00";
}

public partial class UserDetailViewModel : ObservableObject
{
    private readonly Dictionary<string, string> _sidToUsername;
    private readonly Action _navigateBack;

    public UserRow User { get; }

    [ObservableProperty]
    private int _dailyMinutes = 120;

    [ObservableProperty]
    private string _scheduleStart = "08:00";

    [ObservableProperty]
    private string _scheduleEnd = "22:00";

    [ObservableProperty]
    private int _editableUsageMinutes;

    [ObservableProperty]
    private int _todayBonusMinutes;

    [ObservableProperty]
    private ObservableCollection<DayScheduleRow> _weeklySchedules = [];

    [ObservableProperty]
    private ObservableCollection<AppUsageRecord> _appUsageRecords = [];

    [ObservableProperty]
    private ObservableCollection<EventRecord> _eventRecords = [];
    [ObservableProperty]
    private ObservableCollection<ScheduleException> _upcomingExceptions = [];

    [ObservableProperty]
    private DateTime _newExceptionDate = ControlTime.Current.StartOfToday.AddDays(1); // a day of the Control Time Zone

    [ObservableProperty]
    private int _newExceptionMinutes = 120;

    [ObservableProperty]
    private string _newExceptionStart = "08:00";

    [ObservableProperty]
    private string _newExceptionEnd = "22:00";

    // Server Mode (central-policy-server, design D12, spec "The Admin app is read-only for the policy in Server Mode"):
    // the limits, the day schedules and the schedule exceptions are read-only, with the text that names the server.
    // The Bonus Minutes and the usage of today stay editable.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPolicyEditable))]
    private bool _isServerMode;

    public bool IsPolicyEditable => !IsServerMode;

    [ObservableProperty]
    private string _managedText = string.Empty;

    public UserDetailViewModel(UserRow user, Dictionary<string, string> sidToUsername, Action navigateBack)
    {
        User = user;
        _sidToUsername = sidToUsername;
        _navigateBack = navigateBack;
        RefreshMode();
    }

    /// <summary>Reads the mode again (the row of <c>server_link</c>).</summary>
    private void RefreshMode()
    {
        ParentalControl.Core.Data.ServerLink? link = null;
        try { link = ServerMode.Refresh(); }
        catch { link = ServerMode.Link; }
        IsServerMode = link is not null;
        ManagedText = link is null ? string.Empty : ServerLinkStatus.ReadOnlyEditors(link.ServerUrl);
    }

    /// <summary>True if the policy can change here. Else it shows the text that names the server and returns false.</summary>
    private bool EnsurePolicyEditable()
    {
        RefreshMode();
        if (!IsServerMode)
            return true;
        MessageBox.Show(ManagedText, "Managed by the server", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    public void LoadAll()
    {
        RefreshMode();
        RefreshUser();
        LoadLimitFields();
        LoadWeeklySchedule();
        LoadAppUsage();
        RefreshEvents();
        LoadUpcomingExceptions();
        EditableUsageMinutes = User.TodayMinutesUsed;
    }

    [RelayCommand]
    private void GoBack()
    {
        _navigateBack();
    }

    [RelayCommand]
    private void RefreshUser()
    {
        User.RefreshUsage();
        User.RefreshLimits();
        LoadLimitFields();
        EditableUsageMinutes = User.TodayMinutesUsed;

        var today = ControlTime.Current.Today;
        var usage = UsageRepository.GetUsage(User.Id, today);
        TodayBonusMinutes = usage?.BonusMinutes ?? 0;
    }

    [RelayCommand]
    private void AddBonus15() => GrantBonus(15);

    [RelayCommand]
    private void AddBonus30() => GrantBonus(30);

    [RelayCommand]
    private void AddBonus60() => GrantBonus(60);

    private void GrantBonus(int minutes)
    {
        var today = ControlTime.Current.Today;
        // bonus-moves-today-end, design D7: in Local Mode the grant moves today's end when its time does not fit. In Server
        // Mode the schedule belongs to the Policy Server, so the grant only adds the bonus.
        TimeOnly? movedEnd = null;
        if (IsServerMode)
            UsageRepository.AddBonusMinutes(User.Id, today, minutes);
        else
            movedEnd = TodayCommands.GrantToday(User.Id, today, minutes);
        EventRepository.LogEvent(User.Sid, EventType.LOGIN, movedEnd is { } end
            ? $"Admin granted +{minutes}m bonus time, today until {Domain.Schedule.TodayEnd.Text(end)}"
            : $"Admin granted +{minutes}m bonus time");
        RefreshUser();
        var endText = movedEnd is { } moved ? $" Today's end moved to {Domain.Schedule.TodayEnd.Text(moved)} so that the time fits." : "";
        MessageBox.Show($"Granted +{minutes} minutes bonus screen time for today.{endText}", "Bonus Added", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void LoadWeeklySchedule()
    {
        var existing = ScheduleRepository.GetWeeklySchedule(User.Id).ToDictionary(s => s.DayOfWeek, s => s);
        var list = new ObservableCollection<DayScheduleRow>();

        // Order: Monday (1) to Friday (5), Saturday (6), Sunday (0)
        var dayOrder = new[]
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
            DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
        };

        foreach (var day in dayOrder)
        {
            if (existing.TryGetValue(day, out var s))
            {
                list.Add(new DayScheduleRow
                {
                    DayOfWeek = day,
                    IsCustom = true,
                    DailyMinutes = s.DailyMinutes,
                    ScheduleStart = s.ScheduleStart.ToString("HH:mm"),
                    ScheduleEnd = s.ScheduleEnd.ToString("HH:mm")
                });
            }
            else
            {
                list.Add(new DayScheduleRow
                {
                    DayOfWeek = day,
                    IsCustom = false,
                    DailyMinutes = DailyMinutes,
                    ScheduleStart = ScheduleStart,
                    ScheduleEnd = ScheduleEnd
                });
            }
        }
        WeeklySchedules = list;
    }

    [RelayCommand]
    private void SaveWeeklySchedule()
    {
        if (!EnsurePolicyEditable())
            return;
        int savedCustomCount = 0;
        foreach (var row in WeeklySchedules)
        {
            if (row.IsCustom)
            {
                if (!TimeOnly.TryParse(row.ScheduleStart, out var start) || !TimeOnly.TryParse(row.ScheduleEnd, out var end))
                {
                    MessageBox.Show($"Invalid time format for {row.DayName}. Use HH:mm.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (start >= end)
                {
                    MessageBox.Show($"The start must be before the end for {row.DayName}.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (row.DailyMinutes < 1 || row.DailyMinutes > 1440)
                {
                    MessageBox.Show($"The minutes for {row.DayName} must be between 1 and 1440.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                ScheduleRepository.SaveDaySchedule(new DaySchedule
                {
                    UserId = User.Id,
                    DayOfWeek = row.DayOfWeek,
                    DailyMinutes = row.DailyMinutes,
                    ScheduleStart = start,
                    ScheduleEnd = end
                });
                savedCustomCount++;
            }
            else
            {
                // Untoggled: delete day override to fall back to baseline default
                ScheduleRepository.DeleteDaySchedule(User.Id, row.DayOfWeek);
            }
        }

        MessageBox.Show($"The 7-day schedule is saved ({savedCustomCount} custom days, {7 - savedCustomCount} days with the default rule).", "Schedule Saved", MessageBoxButton.OK, MessageBoxImage.Information);
        User.RefreshLimits();
    }

    [RelayCommand]
    public void LoadUpcomingExceptions()
    {
        var today = ControlTime.Current.Today;
        var list = ScheduleExceptionRepository.GetUpcomingForUser(User.Id, today);
        UpcomingExceptions = new ObservableCollection<ScheduleException>(list);
    }

    [RelayCommand]
    private void AddException()
    {
        if (!EnsurePolicyEditable())
            return;
        var date = DateOnly.FromDateTime(NewExceptionDate);
        if (!TimeOnly.TryParse(NewExceptionStart, out var start) || !TimeOnly.TryParse(NewExceptionEnd, out var end) || start >= end)
        {
            MessageBox.Show("Invalid times (format HH:mm, the start must be before the end).", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (NewExceptionMinutes < 1 || NewExceptionMinutes > 1440)
        {
            MessageBox.Show("Daily minutes must be between 1 and 1440.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ScheduleExceptionRepository.Upsert(new ScheduleException
        {
            UserId = User.Id,
            ExceptionDate = date,
            DailyMinutes = NewExceptionMinutes,
            ScheduleStart = start,
            ScheduleEnd = end,
            CreatedAt = DateTime.Now
        });

        LoadUpcomingExceptions();
        MessageBox.Show($"The exception for {date:yyyy-MM-dd} is saved.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void DeleteException(ScheduleException? exc)
    {
        if (exc == null) return;
        if (!EnsurePolicyEditable())
            return;
        var confirm = MessageBox.Show($"Delete the exception for {exc.ExceptionDate:yyyy-MM-dd}?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm == MessageBoxResult.Yes)
        {
            ScheduleExceptionRepository.Delete(exc.Id);
            LoadUpcomingExceptions();
        }
    }

    [RelayCommand]
    private void ApplySchoolDaysPreset()
    {
        if (!EnsurePolicyEditable())
            return;
        foreach (var row in WeeklySchedules)
        {
            if (row.DayOfWeek >= DayOfWeek.Monday && row.DayOfWeek <= DayOfWeek.Friday)
            {
                row.IsCustom = true;
                row.DailyMinutes = 60;
                row.ScheduleStart = "08:00";
                row.ScheduleEnd = "20:00";
            }
        }
    }

    [RelayCommand]
    private void ApplyWeekendPreset()
    {
        if (!EnsurePolicyEditable())
            return;
        foreach (var row in WeeklySchedules)
        {
            if (row.DayOfWeek == DayOfWeek.Saturday || row.DayOfWeek == DayOfWeek.Sunday)
            {
                row.IsCustom = true;
                row.DailyMinutes = 180;
                row.ScheduleStart = "09:00";
                row.ScheduleEnd = "23:00";
            }
        }
    }

    [RelayCommand]
    private void ResetAllToDefault()
    {
        if (!EnsurePolicyEditable())
            return;
        foreach (var row in WeeklySchedules)
        {
            row.IsCustom = false;
            row.DailyMinutes = DailyMinutes;
            row.ScheduleStart = ScheduleStart;
            row.ScheduleEnd = ScheduleEnd;
        }
    }

    public void LoadAppUsage()
    {
        var today = ControlTime.Current.Today;
        var apps = AppUsageRepository.GetForUserAndDate(User.Id, today);
        AppUsageRecords = new ObservableCollection<AppUsageRecord>(apps);
    }

    [RelayCommand]
    private void RefreshEvents()
    {
        var events = EventRepository.GetEvents(userSid: User.Sid);
        foreach (var evt in events)
        {
            evt.Username = _sidToUsername.TryGetValue(evt.UserSid, out var name) ? name : evt.UserSid;
        }
        EventRecords = new ObservableCollection<EventRecord>(events);
        LoadAppUsage();
    }

    [RelayCommand]
    private void SetUsage()
    {
        if (EditableUsageMinutes < 0)
        {
            MessageBox.Show("Usage minutes cannot be negative.", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var today = ControlTime.Current.Today;
        UsageRepository.SetUsage(User.Id, today, EditableUsageMinutes);
        User.RefreshUsage();
        EditableUsageMinutes = User.TodayMinutesUsed;
    }

    [RelayCommand]
    private void SetLimits()
    {
        if (!EnsurePolicyEditable())
            return;
        if (!TimeOnly.TryParse(ScheduleStart, out var start) ||
            !TimeOnly.TryParse(ScheduleEnd, out var end))
        {
            MessageBox.Show("Invalid time format. Use HH:mm (e.g., 08:00).", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (start >= end)
        {
            MessageBox.Show("Schedule start must be before schedule end.", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (DailyMinutes < 1 || DailyMinutes > 1440)
        {
            MessageBox.Show("Daily minutes must be between 1 and 1440 (24 hours).", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        LimitRepository.Upsert(new LimitConfig
        {
            UserId = User.Id,
            DailyMinutes = DailyMinutes,
            ScheduleStart = start,
            ScheduleEnd = end
        });
        UserRepository.SetRestricted(User.Id, true);
        User.IsRestricted = true;
        User.RefreshLimits();

        MessageBox.Show("Default limits saved successfully.", "Success",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void RemoveLimits()
    {
        if (!EnsurePolicyEditable())
            return;
        var result = MessageBox.Show(
            $"Remove all limits and schedules for {User.Username}? This will allow unrestricted access.",
            "Confirm Remove Limits", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        LimitRepository.Delete(User.Id);
        ScheduleRepository.DeleteForUser(User.Id);
        UserRepository.SetRestricted(User.Id, false);
        User.IsRestricted = false;
        User.RefreshLimits();

        DailyMinutes = 120;
        ScheduleStart = "08:00";
        ScheduleEnd = "22:00";
        LoadWeeklySchedule();
    }

    private void LoadLimitFields()
    {
        if (User.DailyMinutes.HasValue)
        {
            DailyMinutes = User.DailyMinutes.Value;
            ScheduleStart = User.ScheduleStart ?? "08:00";
            ScheduleEnd = User.ScheduleEnd ?? "22:00";
        }
        else
        {
            DailyMinutes = 120;
            ScheduleStart = "08:00";
            ScheduleEnd = "22:00";
        }
    }
}
