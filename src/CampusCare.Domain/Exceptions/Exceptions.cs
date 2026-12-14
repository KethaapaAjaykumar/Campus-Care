namespace CampusCare.Domain.Exceptions;

public class NotFoundException(string message) : Exception(message);

public class AuthenticationFailedException(string message = "Invalid email or password.") : Exception(message);

public class ForbiddenException(string message = "You do not have permission to perform this action.") : Exception(message);

public class BusinessRuleException(string message) : Exception(message);

public class ConflictException(string message) : Exception(message);
