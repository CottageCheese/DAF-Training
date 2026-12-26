using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Services;

public interface ITokenService
{
    Task<string> GenerateAccessTokenAsync(ApplicationUser user);
    Task<string> CreateRefreshTokenAsync(ApplicationUser user);
    Task<(string AccessToken, string RefreshToken)?> RotateRefreshTokenAsync(string rawRefreshToken);
    Task<bool> RevokeRefreshTokenAsync(string rawRefreshToken);
    Task RevokeAllRefreshTokensForUserAsync(string userId);
}
