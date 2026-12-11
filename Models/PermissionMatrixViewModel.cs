using System;
using System.Collections.Generic;
using BomaFiti.Authorization;

namespace BomaFiti.Models
{
    public class PermissionMatrixViewModel
    {
        public IReadOnlyList<PermissionModule> Modules { get; set; } = Array.Empty<PermissionModule>();

        /// <summary>Ticked boxes, as "module:area:read" / "module:area:write".</summary>
        public HashSet<string> Granted { get; set; } = new();

        public string? EmptyMessage { get; set; }
    }
}