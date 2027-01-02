using System;
using System.Collections.Generic;
using FluentValidation;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.ImportLists.TPDb
{
    public class CustomSettingsValidator : AbstractValidator<TPDbPerformerSettings>
    {
        public CustomSettingsValidator()
        {
            RuleFor(c => c.PerformerId).NotEmpty()
                                       .Must(x => Guid.TryParse(x, out var val))
                                       .When(x => x.PerformerId.IsNotNullOrWhiteSpace() && x.PerformerId.Contains('-'), ApplyConditionTo.CurrentValidator)
                                       .WithMessage("Invalid Performer guid provided")
                                       .Must(x => int.TryParse(x, out var val) && val > 0)
                                       .When(x => x.PerformerId.IsNotNullOrWhiteSpace() && !x.PerformerId.Contains('-'), ApplyConditionTo.CurrentValidator)
                                       .WithMessage("Invalid Performer id provided");
        }
    }

    public class TPDbPerformerSettings : IImportListSettings
    {
        private static readonly CustomSettingsValidator Validator = new CustomSettingsValidator();

        public TPDbPerformerSettings()
        {
            ExcludedSiteIds = new List<int>();
            OwnFolder = true;
        }

        // Required by IImportListSettings interface but not used - URL comes from config
        public string BaseUrl { get; set; }

        [FieldDefinition(0, Label = "Performer Id", HelpText = "The TPDb Performer Guid")]
        public string PerformerId { get; set; }

        [FieldDefinition(1, Label = "Excluded Sites", Hidden = HiddenType.Hidden)]
        public IEnumerable<int> ExcludedSiteIds { get; set; }

        [FieldDefinition(2, Label = "Performer Name", Hidden = HiddenType.Hidden)]
        public string PerformerName { get; set; }

        [FieldDefinition(3, Label = "Performer Image", Hidden = HiddenType.Hidden)]
        public string PerformerImage { get; set; }

        [FieldDefinition(4, Label = "One folder for this performer", Type = FieldType.Checkbox, HelpText = "Put all scenes in one folder with the name of the performer, instead of adding every site")]
        public bool OwnFolder { get; set; }

        public NzbDroneValidationResult Validate()
        {
            return new NzbDroneValidationResult(Validator.Validate(this));
        }
    }
}
