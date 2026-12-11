namespace BomaFiti.Models
{
    public static class AppRoles
    {
        public const string SuperAdmin = "SuperAdmin";
        /// <summary>
        /// Boma Fiti platform staff who work under the SuperAdmin. They see everything
        /// read-only by default; the SuperAdmin decides what else they get.
        /// </summary>
        public const string PlatformAdmin = "PlatformAdmin";

        /// <summary>Either platform role - for controllers every platform user may enter.</summary>
        public const string AnyPlatform = SuperAdmin + "," + PlatformAdmin;
        public const string Owner = "Owner";
        public const string Staff = "Staff";
        public const string Tenant = "Tenant";
    }
}
