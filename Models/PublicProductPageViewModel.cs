namespace BomaFiti.Models;

public sealed record PublicProductPageViewModel(
    string Path,
    string Title,
    string Description,
    string Eyebrow,
    string Headline,
    string Intro,
    string Icon,
    string[] Benefits,
    PublicProductFeature[] Features,
    PublicProductStep[] Steps,
    PublicProductFaq[] Faqs)
{
    public static readonly IReadOnlyDictionary<string, PublicProductPageViewModel> Pages =
        new Dictionary<string, PublicProductPageViewModel>(StringComparer.Ordinal)
        {
            ["portfolio"] = new(
                "/property-management-software", "Property Management Software in Kenya | Boma Fiti",
                "Property management software for Kenyan landlords and property teams. Organise properties, blocks, units, tenants, leases, occupancy and reporting in one workspace.",
                "Property portfolio management · Kenya", "Keep every property, unit and tenancy in one clear view.",
                "Boma Fiti brings the everyday records behind a rental portfolio into one place. Organise multiple properties and blocks, see which units are occupied or vacant, and keep leases, people and billing connected.",
                "bi-buildings-fill",
                ["Multi-property records", "Block and unit inventory", "Tenant and lease records", "Property-scoped team access"],
                [
                    new("One portfolio view", "Group properties, blocks and units so your team can navigate the estate without stitching together spreadsheets.", "bi-buildings"),
                    new("Occupancy and lifecycle", "Track active, pending and dormant properties alongside occupied and vacant units.", "bi-pie-chart"),
                    new("People connected to units", "Keep tenant, lease, rent, water and payment records connected to the unit they belong to.", "bi-people"),
                    new("Property context", "Record property type, purpose, address, optional map coordinates and property images for a more useful record.", "bi-geo-alt")
                ],
                [new("Set up the property", "Record property details, address, purpose and contacts."), new("Organise the estate", "Create blocks and units, then link leases and tenants."), new("Run the portfolio", "Review occupancy, billing, payments, arrears and operational work from the workspace.")],
                [new("Can I manage more than one property?", "Yes. A company can maintain multiple property records and their units in one workspace."), new("Can staff be limited to particular properties?", "The application supports explicit user access grants by property. Administrators should assign each staff member only the properties they need."), new("Does Boma Fiti handle short-stay bookings?", "Property purpose can be recorded, but a booking calendar and guest reservation workflow are not currently part of the public product scope.")]),

            ["billing"] = new(
                "/rental-billing", "Rent, Service Charge & Parking Billing Software | Boma Fiti",
                "Create rental invoices for rent, service charge, parking and other recurring fees. Configure charges at property, block, unit or lease level and track payments and arrears.",
                "Rental billing and collections", "Build a clear monthly bill for each tenant.",
                "Set up the right bill for each tenancy. Choose whether a lease is billed for rent and metered water, then add recurring charges such as service, parking, garbage or security at the scope that fits your portfolio.",
                "bi-receipt-cutoff",
                ["Rent and water choices per lease", "Recurring service and parking charges", "Property, block, unit and lease scopes", "Invoices, receipts and arrears"],
                [
                    new("Build the charge plan", "Assign eligible recurring charges to a property, block, unit or individual lease, with effective dates.", "bi-sliders"),
                    new("Keep differences explicit", "Override a block or property default for a unit or tenant when the agreed charge is different.", "bi-toggles"),
                    new("Issue and track invoices", "Generate invoices, record payments, see arrears and keep payment references with the receipt.", "bi-file-earmark-text"),
                    new("Reconcile bank statements", "Import a bank CSV, map its columns, review each row and match it to a tenant before recording the payment. Direct bank API connectivity depends on provider discovery.", "bi-bank")
                ],
                [new("Choose what applies", "Select rent and water billing on the lease and configure recurring charge assignments."), new("Review the cycle", "Check readings and billing records, then generate the period's invoices."), new("Reconcile receipts", "Record M-Pesa or other payments, or review and match bank statement CSV entries.")],
                [new("Can service charges vary by unit?", "Yes. Recurring charges can be assigned at property, block, unit or lease scope, so a tenant-specific amount can override a broader default."), new("Can parking be billed with rent?", "Parking can be configured as a recurring charge for the relevant units or leases."), new("Does bank CSV import connect directly to my bank?", "No. The current workflow imports a statement CSV for review and matching. A live bank integration requires confirmation of the bank and its supported API.")]),

            ["water"] = new(
                "/water-billing", "Water Meter Reading & Tenant Billing Software | Boma Fiti",
                "Record property water meter readings, apply dated rates, calculate tenant usage charges and keep water billing alongside rent and other property invoices.",
                "Water billing for rental properties", "Make every water reading clear and traceable.",
                "Keep each reading connected to its unit and billing period. Boma Fiti calculates consumption from meter readings and the applicable rate, while the property team can review unusual entries before they become tenant disputes.",
                "bi-droplet-half",
                ["Readings by property and unit", "Dated water rates", "Meter replacement support", "Water charges alongside tenancy billing"],
                [
                    new("Record the reading", "Enter a current reading against a unit and its previous reading for the usage period.", "bi-speedometer2"),
                    new("Apply the right rate", "Keep rate changes dated so billing uses the rate applicable to the reading period.", "bi-calendar2-check"),
                    new("Review exceptions", "Flag unusual usage for review and handle a replaced meter without treating a reset as negative consumption.", "bi-flag"),
                    new("Keep the bill connected", "Link water billing to the tenant's lease and payment history for a clearer account record.", "bi-link-45deg")
                ],
                [new("Set the water rate", "Record the rate and the date from which it applies."), new("Capture unit readings", "Enter readings per property and review calculated consumption."), new("Bill and reconcile", "Add water to the tenant billing cycle and track the resulting invoice and payment.")],
                [new("Can I bill water separately from rent?", "Yes. Water billing is usage-based and its inclusion can be controlled for each lease."), new("What happens when a meter is replaced?", "The reading workflow supports a meter replacement so the new meter can start from its opening reading."), new("Is this the separate water utility product?", "No. This page describes water billing within the property management workflow. Trustline's separate Digital Water Billing System is available at water.trustlinecyber.co.ke.")]),

            ["operations"] = new(
                "/property-operations", "Property Maintenance & Operations Software | Boma Fiti",
                "Organise rental property operations with property blocks, unit records, maintenance requests, team assignments and expense approvals in one workspace.",
                "Property operations and team workflows", "Keep property work moving, with a clear record.",
                "A property portfolio involves more than invoices. Keep basic property context, record maintenance needs, assign work to company staff and submit property expenses for owner review.",
                "bi-tools",
                ["Property and block structure", "Maintenance requests and assignment", "Expense approval workflow", "Property contacts and access"],
                [
                    new("Organise by estate", "Group units into blocks and add property contacts, addresses, optional coordinates and images.", "bi-diagram-3"),
                    new("Track maintenance", "Create a request, set its priority and status, assign a team member and record estimated or final cost.", "bi-wrench-adjustable"),
                    new("Review expenses", "Record an expense against a property or block and track pending approval, approved and paid states.", "bi-clipboard-check"),
                    new("Give teams scoped access", "Use explicit company permissions and property access grants to control what staff can see and do.", "bi-shield-lock")
                ],
                [new("Add property context", "Record the property, its blocks and the staff who need access."), new("Log operational work", "Create maintenance requests and record their assignment, progress and cost."), new("Review spend", "Submit property expenses for review and track the approval and payment state.")],
                [new("Can maintenance requests be assigned?", "Yes. Company team members can be assigned, and request status and cost can be updated."), new("Can expenses be approved before payment?", "Yes. The current workflow records pending approval, approved, rejected and paid states."), new("Can caretakers and security staff get access?", "Administrators can create staff accounts, set job titles and explicitly grant module and property access. Role templates and a dedicated visitor workflow are not currently included.")])
        };
}

public sealed record PublicProductFeature(string Title, string Description, string Icon);
public sealed record PublicProductStep(string Title, string Description);
public sealed record PublicProductFaq(string Question, string Answer);
