namespace CampusCare.Domain.Enums;

public enum Priority { Low = 1, Medium = 2, High = 3, Critical = 4 }

public enum TicketStatus
{
    Submitted, Assigned, InProgress, OnHold, Escalated, Resolved, Closed, Reopened, Rejected
}

public enum NotificationType
{
    General, Assignment, StatusChange, Comment, Reminder, SlaBreach, Escalation, Resolution, Duplicate
}

public enum WorkOrderStatus { Planned, InProgress, Completed, Cancelled }

public enum MeasurementSource { Automated, Manual, Reported }
