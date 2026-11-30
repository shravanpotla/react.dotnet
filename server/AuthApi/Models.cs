namespace AuthApi;

public sealed record SignUpRequest(string Email, string Password);
public sealed record SignInRequest(string Email, string Password);

public sealed record UserDto(Guid Id, string Email);
public sealed record AuthResponse(string Token, DateTime ExpiresAtUtc, UserDto User);
public sealed record ApiError(string Code, string Message);
