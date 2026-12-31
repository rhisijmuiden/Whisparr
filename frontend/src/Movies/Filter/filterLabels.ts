import translate from 'Utilities/String/translate';
import {
  FilterGroup,
  FilterRange,
  FilterValue,
  RangeGroup,
  UNKNOWN,
} from './movieFilter';

const GROUP_LABELS: Record<FilterGroup | RangeGroup, string> = {
  genre: 'Genre',
  language: 'Language',
  studio: 'Studio',
  performer: 'Performer',
  quality: 'Quality',
  year: 'Year',
  runtime: 'MovieFilterLength',
};

const UNKNOWN_LABELS: Partial<Record<FilterGroup, string>> = {
  genre: 'MovieFilterUnknownGenre',
  language: 'MovieFilterUnknownLanguage',
  quality: 'MovieFilterUnknownQuality',
};

export function getGroupLabel(group: FilterGroup | RangeGroup) {
  return translate(GROUP_LABELS[group]);
}

export function getValueLabel(
  group: FilterGroup,
  { key, label }: Pick<FilterValue, 'key' | 'label'>
) {
  return key === UNKNOWN
    ? translate(UNKNOWN_LABELS[group] ?? 'Unknown')
    : label;
}

export function getRangeLabel(group: RangeGroup, { from, to }: FilterRange) {
  let label = '';

  if (from != null && to != null) {
    label =
      from === to
        ? `${from}`
        : translate('MovieFilterRangeBetween', {
            from: Math.min(from, to),
            to: Math.max(from, to),
          });
  } else if (from != null) {
    label = translate('MovieFilterRangeFrom', { from });
  } else if (to != null) {
    label = translate('MovieFilterRangeTo', { to });
  }

  return group === 'runtime'
    ? translate('MovieFilterMinutes', { range: label })
    : label;
}
