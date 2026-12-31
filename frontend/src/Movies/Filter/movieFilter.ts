import type Movie from '../Movie';

export type FilterGroup =
  | 'genre'
  | 'language'
  | 'studio'
  | 'performer'
  | 'quality';

export type MatchAllGroup = 'genre' | 'performer';
export type RangeGroup = 'year' | 'runtime';
export type FilterMode = 'include' | 'exclude';

export interface FilterValue {
  // Lower case, UNKNOWN for movies without a value
  key: string;
  label: string;
  mode: FilterMode;
}

export interface FilterRange {
  from: number | null;
  to: number | null;
}

export interface MovieFilter {
  values: Record<FilterGroup, FilterValue[]>;
  matchAll: Record<MatchAllGroup, boolean>;
  ranges: Record<RangeGroup, FilterRange>;
}

export interface FilterOption {
  key: string;
  label: string;
  // Number of movies that have it, whatever the filter
  total: number;
}

export interface IndexedMovie {
  movie: Movie;
  keys: Record<FilterGroup, string[]>;
}

export interface MovieFilterIndex {
  items: IndexedMovie[];
  options: Record<FilterGroup, FilterOption[]>;
  bounds: Record<RangeGroup, FilterRange>;
  hasStudioLanguages: boolean;
}

export type FacetCounts = Record<FilterGroup, Map<string, number>>;

export const UNKNOWN = '';

export const FILTER_GROUPS: FilterGroup[] = [
  'genre',
  'language',
  'studio',
  'performer',
  'quality',
];

export const RANGE_GROUPS: RangeGroup[] = ['year', 'runtime'];

const UNKNOWN_GROUPS: FilterGroup[] = ['genre', 'language', 'quality'];
const MAX_RANGE_VALUE = 99999;

export const EMPTY_FILTER: MovieFilter = {
  values: { genre: [], language: [], studio: [], performer: [], quality: [] },
  matchAll: { genre: false, performer: false },
  ranges: {
    year: { from: null, to: null },
    runtime: { from: null, to: null },
  },
};

const collator = new Intl.Collator('en', {
  numeric: true,
  sensitivity: 'base',
});

export function hasUnknown(group: FilterGroup) {
  return UNKNOWN_GROUPS.includes(group);
}

export function hasMatchAll(group: FilterGroup): group is MatchAllGroup {
  return group === 'genre' || group === 'performer';
}

export function normalizeText(value = '') {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();
}

/*
 * Languages
 */

const languageKeys = new Map<string, string>();
const languageNames = new Map<string, string>();
let displayNames: Intl.DisplayNames | null | undefined = undefined;

/**
 * One key for the different codes of a language: 'eng' and 'EN' are 'en'.
 */
export function getLanguageKey(code: string) {
  const known = languageKeys.get(code);

  if (known != null) {
    return known;
  }

  let key = code.trim().toLowerCase();

  try {
    key = (Intl.getCanonicalLocales(key)[0] ?? key).toLowerCase();
  } catch {
    // Not a language code, keep it as it came
  }

  key = key === 'und' ? UNKNOWN : key;
  languageKeys.set(code, key);

  return key;
}

export function getLanguageName(code: string) {
  const key = getLanguageKey(code);
  const known = languageNames.get(key);

  if (known != null) {
    return known;
  }

  let name: string | undefined = undefined;

  try {
    if (displayNames === undefined) {
      displayNames = new Intl.DisplayNames(['en'], { type: 'language' });
    }

    name = displayNames?.of(key);
  } catch {
    // Not a language code, or a browser without Intl.DisplayNames
    displayNames = displayNames ?? null;
  }

  const result = !name || name.toLowerCase() === key ? key.toUpperCase() : name;

  languageNames.set(key, result);

  return result;
}

/*
 * Index of the library: everything that does not depend on the filter
 */

function isText(value: unknown): value is string {
  return typeof value === 'string' && !!value.trim();
}

function getLabels(movie: Movie, group: FilterGroup): string[] {
  switch (group) {
    case 'genre':
      return (movie.genres ?? []).filter(isText);
    case 'language':
      return (movie.languages ?? []).filter(isText);
    case 'studio':
      return [movie.studioTitle].filter(isText);
    case 'performer':
      return (movie.performers ?? []).map((p) => p.name).filter(isText);
    default:
      return [movie.qualityName].filter(isText);
  }
}

export function getValueKey(group: FilterGroup, label: string) {
  return group === 'language'
    ? getLanguageKey(label)
    : label.trim().toLowerCase();
}

function extendBounds(bounds: FilterRange, value?: number) {
  if (value) {
    bounds.from = Math.min(bounds.from ?? value, value);
    bounds.to = Math.max(bounds.to ?? value, value);
  }
}

export function buildIndex(movies: readonly Movie[]): MovieFilterIndex {
  const found = {} as Record<FilterGroup, Map<string, FilterOption>>;
  const bounds: Record<RangeGroup, FilterRange> = {
    year: { from: null, to: null },
    runtime: { from: null, to: null },
  };
  let hasStudioLanguages = false;

  FILTER_GROUPS.forEach((group) => {
    found[group] = new Map();
  });

  const items = movies.map((movie) => {
    const keys = {} as Record<FilterGroup, string[]>;

    extendBounds(bounds.year, movie.year);
    extendBounds(bounds.runtime, movie.runtime);
    hasStudioLanguages =
      hasStudioLanguages || movie.languageSource === 'studio';

    FILTER_GROUPS.forEach((group) => {
      const options = found[group];
      const own = new Set<string>();

      getLabels(movie, group).forEach((label) => {
        const key = getValueKey(group, label);

        if (key === UNKNOWN || own.has(key)) {
          return;
        }

        const option = options.get(key);

        own.add(key);

        if (option) {
          option.total++;
        } else {
          options.set(key, {
            key,
            label: group === 'language' ? getLanguageName(key) : label.trim(),
            total: 1,
          });
        }
      });

      if (!own.size && hasUnknown(group)) {
        const option = options.get(UNKNOWN);

        own.add(UNKNOWN);

        if (option) {
          option.total++;
        } else {
          options.set(UNKNOWN, { key: UNKNOWN, label: '', total: 1 });
        }
      }

      keys[group] = [...own];
    });

    return { movie, keys };
  });

  const options = {} as Record<FilterGroup, FilterOption[]>;

  // Most used first. Not by the live counts, so rows never move while choosing.
  FILTER_GROUPS.forEach((group) => {
    options[group] = [...found[group].values()].sort(
      (a, b) => b.total - a.total || collator.compare(a.label, b.label)
    );
  });

  return { items, options, bounds, hasStudioLanguages };
}

/*
 * Matching
 */

interface CompiledGroup {
  include: string[];
  exclude: Set<string>;
  isAll: boolean;
}

function matchesGroup(
  keys: string[],
  { include, exclude, isAll }: CompiledGroup
) {
  if (exclude.size && keys.some((key) => exclude.has(key))) {
    return false;
  }

  if (!include.length) {
    return true;
  }

  return isAll
    ? include.every((key) => keys.includes(key))
    : include.some((key) => keys.includes(key));
}

function matchesRange(value: number | undefined, { from, to }: FilterRange) {
  if (from == null && to == null) {
    return true;
  }

  // Unknown falls outside every range
  if (!value) {
    return false;
  }

  // From and to the wrong way around still means the years in between
  const isSwapped = from != null && to != null && from > to;
  const low = isSwapped ? to : from;
  const high = isSwapped ? from : to;

  return (low == null || value >= low) && (high == null || value <= high);
}

/**
 * Filters and counts in one pass. The count of a value is the number of movies
 * that have it with all other groups applied: a movie that only fails in one
 * group still counts for the values of that group.
 *
 * isCounted limits the counts to the movies that the rest of the page shows.
 */
export function applyFilter(
  items: IndexedMovie[],
  filter: MovieFilter,
  isCounted: (movie: Movie) => boolean = () => true
) {
  const compiled = FILTER_GROUPS.map((group) => {
    const values = filter.values[group];

    return {
      include: values.filter((v) => v.mode === 'include').map((v) => v.key),
      exclude: new Set(
        values.filter((v) => v.mode === 'exclude').map((v) => v.key)
      ),
      isAll: hasMatchAll(group) && filter.matchAll[group],
    };
  });

  const { year, runtime } = filter.ranges;
  const matches: Movie[] = [];
  const counts = {} as FacetCounts;

  const add = (group: FilterGroup, keys: string[]) => {
    const groupCounts = counts[group];

    for (const key of keys) {
      groupCounts.set(key, (groupCounts.get(key) ?? 0) + 1);
    }
  };

  FILTER_GROUPS.forEach((group) => {
    counts[group] = new Map();
  });

  const inRange = items.filter(
    ({ movie }) =>
      matchesRange(movie.year, year) && matchesRange(movie.runtime, runtime)
  );

  for (const { movie, keys } of inRange) {
    let failures = 0;
    let failed: FilterGroup | null = null;

    for (let i = 0; i < FILTER_GROUPS.length && failures < 2; i++) {
      const group = FILTER_GROUPS[i];

      if (!matchesGroup(keys[group], compiled[i])) {
        failures++;
        failed = group;
      }
    }

    if (!failures) {
      matches.push(movie);
    }

    if (failures < 2 && isCounted(movie)) {
      if (failed) {
        add(failed, keys[failed]);
      } else {
        FILTER_GROUPS.forEach((group) => add(group, keys[group]));
      }
    }
  }

  return { matches, counts };
}

/*
 * Changing a filter
 */

export function getMode(
  filter: MovieFilter,
  group: FilterGroup,
  key: string
): FilterMode | null {
  return filter.values[group].find((v) => v.key === key)?.mode ?? null;
}

export function setMode(
  filter: MovieFilter,
  group: FilterGroup,
  { key, label }: Pick<FilterValue, 'key' | 'label'>,
  mode: FilterMode | null
): MovieFilter {
  const current = filter.values[group];
  const isKnown = current.some((v) => v.key === key);
  let values: FilterValue[] = current;

  if (!mode) {
    values = current.filter((v) => v.key !== key);
  } else if (isKnown) {
    values = current.map((v) => (v.key === key ? { ...v, mode } : v));
  } else {
    values = [...current, { key, label, mode }];
  }

  return { ...filter, values: { ...filter.values, [group]: values } };
}

export function setRange(
  filter: MovieFilter,
  group: RangeGroup,
  range: FilterRange
): MovieFilter {
  return { ...filter, ranges: { ...filter.ranges, [group]: range } };
}

export function setMatchAll(
  filter: MovieFilter,
  group: MatchAllGroup,
  isAll: boolean
): MovieFilter {
  return { ...filter, matchAll: { ...filter.matchAll, [group]: isAll } };
}

export function countActive(filter: MovieFilter, groups = FILTER_GROUPS) {
  return (
    groups.reduce((acc, group) => acc + filter.values[group].length, 0) +
    RANGE_GROUPS.filter((group) => isRangeActive(filter.ranges[group])).length
  );
}

export function isRangeActive({ from, to }: FilterRange) {
  return from != null || to != null;
}

/*
 * Remembered filter
 */

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function parseNumber(value: unknown) {
  return typeof value === 'number' &&
    Number.isInteger(value) &&
    value >= 0 &&
    value <= MAX_RANGE_VALUE
    ? value
    : null;
}

function parseValues(group: FilterGroup, stored: unknown): FilterValue[] {
  if (!Array.isArray(stored)) {
    return [];
  }

  const values = new Map<string, FilterValue>();

  stored.forEach((value: unknown) => {
    if (
      !isRecord(value) ||
      typeof value.key !== 'string' ||
      (value.mode !== 'include' && value.mode !== 'exclude') ||
      (value.key === UNKNOWN && !hasUnknown(group))
    ) {
      return;
    }

    const { key, label, mode } = value;

    values.set(key, { key, label: isText(label) ? label : key, mode });
  });

  return [...values.values()];
}

/**
 * Keeps every part that makes sense and forgets the rest, whatever is stored.
 */
export function parseFilter(stored: string | null): MovieFilter {
  let data: unknown = null;

  try {
    data = JSON.parse(stored ?? 'null');
  } catch {
    return EMPTY_FILTER;
  }

  if (!isRecord(data)) {
    return EMPTY_FILTER;
  }

  const values = isRecord(data.values) ? data.values : {};
  const matchAll = isRecord(data.matchAll) ? data.matchAll : {};
  const ranges = isRecord(data.ranges) ? data.ranges : {};

  const parseRange = (range: unknown): FilterRange => ({
    from: isRecord(range) ? parseNumber(range.from) : null,
    to: isRecord(range) ? parseNumber(range.to) : null,
  });

  return {
    values: {
      genre: parseValues('genre', values.genre),
      language: parseValues('language', values.language),
      studio: parseValues('studio', values.studio),
      performer: parseValues('performer', values.performer),
      quality: parseValues('quality', values.quality),
    },
    matchAll: {
      genre: matchAll.genre === true,
      performer: matchAll.performer === true,
    },
    ranges: {
      year: parseRange(ranges.year),
      runtime: parseRange(ranges.runtime),
    },
  };
}
