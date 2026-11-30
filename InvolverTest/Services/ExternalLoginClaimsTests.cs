using System.Security.Claims;

using Involver.Common;

using NUnit.Framework;

namespace InvolverTest.Services
{
    [TestFixture]
    public class ExternalLoginClaimsTests
    {
        [TestCase("reader@gmail.com", "true", "reader@gmail.com", true)]
        [TestCase("reader@gmail.com", "True", "Reader@Gmail.com", true)]
        [TestCase("reader@gmail.com", "false", "reader@gmail.com", false)]
        [TestCase("reader@gmail.com", null, "reader@gmail.com", false)]
        [TestCase("reader@gmail.com", "true", "other@gmail.com", false)]
        [TestCase(null, "true", "reader@gmail.com", false)]
        public void IsVerifiedEmail_WithProviderClaims_ReturnsExpected(string? providerEmail, string? verified, string inputEmail, bool expected)
        {
            var identity = new ClaimsIdentity("Google");
            if (providerEmail is not null)
            {
                identity.AddClaim(new Claim(ClaimTypes.Email, providerEmail));
            }

            if (verified is not null)
            {
                identity.AddClaim(new Claim(ExternalLoginClaims.EmailVerified, verified));
            }

            var result = ExternalLoginClaims.IsVerifiedEmail(new ClaimsPrincipal(identity), inputEmail);

            Assert.That(result, Is.EqualTo(expected));
        }
    }
}
