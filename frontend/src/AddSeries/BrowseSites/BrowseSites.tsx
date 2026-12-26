import classNames from 'classnames';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import * as commandNames from 'Commands/commandNames';
import Alert from 'Components/Alert';
import CheckInput from 'Components/Form/CheckInput';
import SelectInput, { SelectInputOption } from 'Components/Form/SelectInput';
import TextInput from 'Components/Form/TextInput';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import useDebounce from 'Helpers/Hooks/useDebounce';
import usePrevious from 'Helpers/Hooks/usePrevious';
import { icons, kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createAllSitesSelector from 'Store/Selectors/createAllSitesSelector';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import { InputChanged } from 'typings/inputs';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import styles from './BrowseSites.css';

const PAGE_SIZE = 48;
const FILTER_STORAGE_KEY = 'whisparr.browseSites.filters';

type SiteStatus = 'active' | 'ended' | 'unknown';
type StatusFilter = 'all' | SiteStatus;

interface BrowseSite {
  tpdbId: number;
  title: string;
  shortName?: string;
  network?: string;
  url?: string;
  logo?: string;
  poster?: string;
  favicon?: string;
  inLibrary: boolean;
  country?: string;
  language?: string;
  categories?: string[];
  status?: SiteStatus;
  statusReason?: 'metadata' | 'noNewScenes';
  sceneCount?: number;
  firstRelease?: string;
  lastRelease?: string;
  detailsChecked?: boolean;
}

interface SiteFacet {
  value: string;
  count: number;
}

interface BrowseSitesPage {
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
  records: BrowseSite[];
  source: 'catalog' | 'live';
  facets: {
    networks: SiteFacet[];
    countries: SiteFacet[];
    categories: SiteFacet[];
    languages: SiteFacet[];
    statuses: SiteFacet[];
  };
  catalog: {
    totalSites: number;
    checkedSites: number;
    lastListRefresh?: string;
    lastDetailsRefresh?: string;
    hasApiKey: boolean;
  };
}

interface Filters {
  status: StatusFilter;
  endedAfterMonths: number;
  network: string;
  country: string;
  category: string;
  language: string;
  sort: string;
  hideInLibrary: boolean;
}

const DEFAULT_FILTERS: Filters = {
  status: 'all',
  endedAfterMonths: 6,
  network: '',
  country: '',
  category: '',
  language: '',
  sort: 'title',
  hideInLibrary: false,
};

function loadFilters(): Filters {
  try {
    const stored = window.localStorage.getItem(FILTER_STORAGE_KEY);

    return stored
      ? { ...DEFAULT_FILTERS, ...(JSON.parse(stored) as Partial<Filters>) }
      : DEFAULT_FILTERS;
  } catch {
    return DEFAULT_FILTERS;
  }
}

let regionNames: Intl.DisplayNames | null = null;

function getCountryName(code: string) {
  try {
    if (!regionNames) {
      regionNames = new Intl.DisplayNames(
        [document.documentElement.lang || navigator.language || 'en'],
        { type: 'region' }
      );
    }

    return regionNames.of(code.toUpperCase()) ?? code;
  } catch {
    return code;
  }
}

let languageNames: Intl.DisplayNames | null = null;

export function getLanguageName(code: string) {
  try {
    if (!languageNames) {
      languageNames = new Intl.DisplayNames(['en'], { type: 'language' });
    }

    return languageNames.of(code.toLowerCase()) ?? code;
  } catch {
    return code;
  }
}

function getFlag(code: string) {
  if (!/^[A-Za-z]{2}$/.test(code)) {
    return '';
  }

  return String.fromCodePoint(
    ...code
      .toUpperCase()
      .split('')
      .map((c) => 0x1f1e6 + c.charCodeAt(0) - 65)
  );
}

function formatDate(value?: string) {
  if (!value) {
    return '';
  }

  return new Date(value).toLocaleDateString(undefined, {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
  });
}

function StatusBadge({ site }: { site: BrowseSite }) {
  if (!site.detailsChecked && site.status !== 'ended') {
    return (
      <span
        className={classNames(styles.status, styles.statusUnknown)}
        title={translate('SiteStatusUnknownHelpText')}
      >
        {translate('SiteStatusChecking')}
      </span>
    );
  }

  if (site.status === 'ended') {
    return (
      <span
        className={classNames(styles.status, styles.statusEnded)}
        title={
          site.statusReason === 'metadata'
            ? translate('SiteEndedByMetadata')
            : translate('SiteEndedNoNewScenes')
        }
      >
        {translate('SiteStatusEnded')}
      </span>
    );
  }

  if (site.status === 'active') {
    return (
      <span className={classNames(styles.status, styles.statusActive)}>
        <span className={styles.pulse} />
        {translate('SiteStatusActive')}
      </span>
    );
  }

  return (
    <span
      className={classNames(styles.status, styles.statusUnknown)}
      title={translate('SiteStatusUnknownHelpText')}
    >
      {translate('SiteStatusUnknown')}
    </span>
  );
}

function SiteCard({
  site,
  isInLibrary,
  titleSlug,
  onCategoryPress,
}: {
  site: BrowseSite;
  isInLibrary: boolean;
  titleSlug?: string;
  onCategoryPress: (category: string) => void;
}) {
  const [logoFailed, setLogoFailed] = useState(false);
  const image = site.logo || site.poster || site.favicon;

  const handleLogoError = useCallback(() => {
    setLogoFailed(true);
  }, []);

  const categories = site.categories ?? [];

  return (
    <div
      className={classNames(
        styles.card,
        site.status === 'ended' && styles.cardEnded
      )}
    >
      <div className={styles.logoContainer}>
        {site.status ? (
          <div className={styles.statusPosition}>
            <StatusBadge site={site} />
          </div>
        ) : null}

        {site.country ? (
          <div
            className={styles.countryBadge}
            title={getCountryName(site.country)}
          >
            {getFlag(site.country)}
          </div>
        ) : null}

        {image && !logoFailed ? (
          <img
            className={styles.logo}
            src={image}
            alt={site.title}
            loading="lazy"
            onError={handleLogoError}
          />
        ) : (
          <div className={styles.logoFallback}>{site.title}</div>
        )}
      </div>

      <div className={styles.body}>
        <div className={styles.title}>{site.title}</div>
        {site.network && site.network !== site.title ? (
          <div className={styles.network}>{site.network}</div>
        ) : null}

        {site.detailsChecked ? (
          <div className={styles.meta}>
            {site.sceneCount == null ? null : (
              <span>
                {translate('SiteSceneCount', { count: site.sceneCount })}
              </span>
            )}
            {site.lastRelease ? (
              <span title={translate('SiteLastRelease')}>
                <Icon name={icons.CALENDAR} size={11} />{' '}
                {formatDate(site.lastRelease)}
              </span>
            ) : null}
          </div>
        ) : null}

        {categories.length ? (
          <div className={styles.categories}>
            {categories.slice(0, 3).map((category) => (
              <button
                key={category}
                type="button"
                className={styles.chip}
                onClick={() => onCategoryPress(category)}
              >
                {category}
              </button>
            ))}
            {categories.length > 3 ? (
              <span
                className={styles.chipMore}
                title={categories.slice(3).join(', ')}
              >
                +{categories.length - 3}
              </span>
            ) : null}
          </div>
        ) : null}

        <div className={styles.actions}>
          {isInLibrary ? (
            <Link to={titleSlug ? `/site/${titleSlug}` : undefined}>
              <Label kind={kinds.SUCCESS}>{translate('InLibrary')}</Label>
            </Link>
          ) : (
            <Button
              kind={kinds.PRIMARY}
              to={`/add/new?term=${encodeURIComponent(`tpdb:${site.tpdbId}`)}`}
            >
              <Icon name={icons.ADD} /> {translate('Add')}
            </Button>
          )}

          {site.url ? (
            <Link
              className={styles.externalLink}
              to={site.url}
              title={site.url}
            >
              <Icon name={icons.EXTERNAL_LINK} />
            </Link>
          ) : null}
        </div>
      </div>
    </div>
  );
}

function facetOptions(
  facets: SiteFacet[] | undefined,
  allLabel: string,
  current: string,
  getLabel: (value: string) => string = (v) => v
): SelectInputOption[] {
  const options: SelectInputOption[] = [{ key: '', value: allLabel }];
  const list = facets ?? [];

  list.forEach((f) => {
    options.push({
      key: f.value,
      value: `${getLabel(f.value)} (${f.count})`,
    });
  });

  // Keep the chosen value visible even when the search removed it from the facets
  if (current && !list.some((f) => f.value === current)) {
    options.push({ key: current, value: getLabel(current) });
  }

  return options;
}

function BrowseSites() {
  const dispatch = useDispatch();
  const [term, setTerm] = useState('');
  const [page, setPage] = useState(1);
  const [filters, setFilters] = useState<Filters>(loadFilters);
  const query = useDebounce(term.trim(), 400);

  const isRefreshing = useSelector(
    createCommandExecutingSelector(commandNames.REFRESH_SITE_CATALOG)
  );
  const wasRefreshing = usePrevious(isRefreshing);

  const series = useSelector(createAllSitesSelector());

  const librarySlugs = useMemo(() => {
    return series.reduce<Record<number, string>>((acc, s) => {
      acc[s.tvdbId] = s.titleSlug;
      return acc;
    }, {});
  }, [series]);

  useEffect(() => {
    try {
      window.localStorage.setItem(FILTER_STORAGE_KEY, JSON.stringify(filters));
    } catch {
      // Private mode or storage full, filters just won't be remembered
    }
  }, [filters]);

  const { data, isFetching, error, refetch } = useApiQuery<BrowseSitesPage>({
    path: '/sitebrowse',
    queryParams: {
      term: query,
      page,
      pageSize: PAGE_SIZE,
      status: filters.status,
      endedAfterMonths: filters.endedAfterMonths,
      network: filters.network,
      country: filters.country,
      category: filters.category,
      language: filters.language,
      sort: filters.sort,
      hideInLibrary: filters.hideInLibrary,
    },
    queryOptions: {
      placeholderData: (previous) => previous,
      staleTime: 60 * 1000,
      // While sites on screen are still being checked, pick up their details as they arrive
      refetchInterval: (q) =>
        q.state.data?.records.some((r) => !r.detailsChecked)
          ? 10 * 1000
          : false,
    },
  });

  useEffect(() => {
    if (wasRefreshing && !isRefreshing) {
      refetch();
    }
  }, [wasRefreshing, isRefreshing, refetch]);

  const updateFilter = useCallback(
    <K extends keyof Filters>(key: K, value: Filters[K]) => {
      setFilters((f) => ({ ...f, [key]: value }));
      setPage(1);
    },
    []
  );

  const handleTermChange = useCallback(({ value }: InputChanged<string>) => {
    setTerm(value);
    setPage(1);
  }, []);

  const handleClearPress = useCallback(() => {
    setTerm('');
    setPage(1);
  }, []);

  const handleSelectChange = useCallback(
    ({ name, value }: InputChanged<string>) => {
      if (name === 'endedAfterMonths') {
        updateFilter('endedAfterMonths', Number(value));
      } else {
        updateFilter(
          name as 'network' | 'country' | 'category' | 'language' | 'sort',
          value
        );
      }
    },
    [updateFilter]
  );

  const handleHideInLibraryChange = useCallback(
    ({ value }: InputChanged<boolean>) => {
      updateFilter('hideInLibrary', value);
    },
    [updateFilter]
  );

  const handleCategoryPress = useCallback(
    (category: string) => {
      updateFilter('category', category);
    },
    [updateFilter]
  );

  const handleResetPress = useCallback(() => {
    setFilters(DEFAULT_FILTERS);
    setPage(1);
  }, []);

  const handleRefreshPress = useCallback(() => {
    dispatch(
      executeCommand({
        name: commandNames.REFRESH_SITE_CATALOG,
        refreshList: true,
      })
    );
  }, [dispatch]);

  const handlePreviousPress = useCallback(() => {
    setPage((p) => Math.max(1, p - 1));
  }, []);

  const handleNextPress = useCallback(() => {
    setPage((p) => p + 1);
  }, []);

  const isCatalog = data?.source === 'catalog';

  const records = useMemo(() => {
    const all = data?.records ?? [];

    // The server already hides library sites for the catalog, the live list still needs it here
    return filters.hideInLibrary && !isCatalog
      ? all.filter((s) => !s.inLibrary && !librarySlugs[s.tpdbId])
      : all;
  }, [data, filters.hideInLibrary, isCatalog, librarySlugs]);

  const statusCounts = useMemo(() => {
    const counts: Record<string, number> = {};
    (data?.facets?.statuses ?? []).forEach((f) => {
      counts[f.value] = f.count;
    });
    counts.all = Object.values(counts).reduce((a, b) => a + b, 0);
    return counts;
  }, [data]);

  const networkOptions = useMemo(
    () =>
      facetOptions(
        data?.facets?.networks,
        translate('AllNetworks'),
        filters.network
      ),
    [data, filters.network]
  );

  const countryOptions = useMemo(() => {
    const options = facetOptions(
      data?.facets?.countries?.filter((f) => f.value),
      translate('AllCountries'),
      filters.country,
      (code) => `${getFlag(code)} ${getCountryName(code)}`
    );
    const unknown = data?.facets?.countries?.find((f) => !f.value);

    if (unknown) {
      options.push({
        key: 'none',
        value: `${translate('CountryUnknown')} (${unknown.count})`,
      });
    }

    return options;
  }, [data, filters.country]);

  const categoryOptions = useMemo(
    () =>
      facetOptions(
        data?.facets?.categories,
        translate('AllCategories'),
        filters.category
      ),
    [data, filters.category]
  );

  const languageOptions = useMemo(() => {
    const options = facetOptions(
      data?.facets?.languages?.filter((f) => f.value),
      translate('AllLanguages'),
      filters.language,
      getLanguageName
    );
    const unknown = data?.facets?.languages?.find((f) => !f.value);

    if (unknown) {
      options.push({
        key: 'none',
        value: `${translate('LanguageUnknown')} (${unknown.count})`,
      });
    }

    return options;
  }, [data, filters.language]);

  const endedOptions: SelectInputOption[] = useMemo(
    () =>
      [3, 6, 12, 24].map((m) => ({
        key: m,
        value: translate('EndedAfterMonthsOption', { months: m }),
      })),
    []
  );

  const sortOptions: SelectInputOption[] = useMemo(
    () => [
      { key: 'title', value: translate('SortByName') },
      { key: 'latest', value: translate('SortByLatestScene') },
      { key: 'scenes', value: translate('SortBySceneCount') },
      { key: 'network', value: translate('Network') },
    ],
    []
  );

  const statusTabs: { key: StatusFilter; label: string }[] = [
    { key: 'all', label: translate('All') },
    { key: 'active', label: translate('SiteStatusActive') },
    { key: 'ended', label: translate('SiteStatusEnded') },
    { key: 'unknown', label: translate('SiteStatusUnknown') },
  ];

  const hasActiveFilters =
    filters.status !== DEFAULT_FILTERS.status ||
    filters.network !== '' ||
    filters.country !== '' ||
    filters.category !== '' ||
    filters.language !== '' ||
    filters.hideInLibrary;

  const totalPages = data?.totalPages ?? 1;
  const catalog = data?.catalog;
  const checkedPercent =
    catalog && catalog.totalSites
      ? Math.round((catalog.checkedSites / catalog.totalSites) * 100)
      : 0;

  return (
    <PageContent title={translate('BrowseSites')}>
      <PageContentBody>
        <div className={styles.searchContainer}>
          <div className={styles.searchIconContainer}>
            <Icon name={icons.SEARCH} size={20} />
          </div>

          <TextInput
            className={styles.searchInput}
            name="browseSitesFilter"
            value={term}
            placeholder={translate('BrowseSitesPlaceholder')}
            autoFocus={true}
            onChange={handleTermChange}
          />

          <Button className={styles.clearButton} onPress={handleClearPress}>
            <Icon name={icons.REMOVE} size={20} />
          </Button>
        </div>

        <div className={styles.filterPanel}>
          <div className={styles.segmented} role="tablist">
            {statusTabs.map((tab) => (
              <button
                key={tab.key}
                type="button"
                role="tab"
                aria-selected={filters.status === tab.key}
                disabled={!isCatalog}
                className={classNames(
                  styles.segment,
                  filters.status === tab.key && styles.segmentSelected
                )}
                onClick={() => updateFilter('status', tab.key)}
              >
                {tab.label}
                {isCatalog && statusCounts[tab.key] != null ? (
                  <span className={styles.segmentCount}>
                    {statusCounts[tab.key].toLocaleString()}
                  </span>
                ) : null}
              </button>
            ))}
          </div>

          <div className={styles.filterGrid}>
            <label className={styles.filter}>
              <span className={styles.filterLabel}>{translate('Network')}</span>
              <SelectInput
                name="network"
                value={filters.network}
                values={networkOptions}
                isDisabled={!isCatalog}
                onChange={handleSelectChange}
              />
            </label>

            <label className={styles.filter}>
              <span className={styles.filterLabel}>{translate('Country')}</span>
              <SelectInput
                name="country"
                value={filters.country}
                values={countryOptions}
                isDisabled={!isCatalog}
                onChange={handleSelectChange}
              />
            </label>

            <label className={styles.filter}>
              <span className={styles.filterLabel}>
                {translate('Category')}
              </span>
              <SelectInput
                name="category"
                value={filters.category}
                values={categoryOptions}
                isDisabled={!isCatalog}
                onChange={handleSelectChange}
              />
            </label>

            <label className={styles.filter}>
              <span className={styles.filterLabel}>
                {translate('Language')}
              </span>
              <SelectInput
                name="language"
                value={filters.language}
                values={languageOptions}
                isDisabled={!isCatalog}
                onChange={handleSelectChange}
              />
            </label>

            <label className={styles.filter}>
              <span
                className={styles.filterLabel}
                title={translate('EndedAfterHelpText')}
              >
                {translate('EndedAfter')}
              </span>
              <SelectInput
                name="endedAfterMonths"
                value={filters.endedAfterMonths}
                values={endedOptions}
                isDisabled={!isCatalog}
                onChange={handleSelectChange}
              />
            </label>

            <label className={styles.filter}>
              <span className={styles.filterLabel}>{translate('SortBy')}</span>
              <SelectInput
                name="sort"
                value={filters.sort}
                values={sortOptions}
                isDisabled={!isCatalog}
                onChange={handleSelectChange}
              />
            </label>
          </div>

          <div className={styles.options}>
            <CheckInput
              containerClassName={styles.hideInLibrary}
              name="hideInLibrary"
              value={filters.hideInLibrary}
              helpText={translate('HideSitesInLibrary')}
              onChange={handleHideInLibraryChange}
            />

            <div className={styles.optionsRight}>
              {hasActiveFilters ? (
                <Button onPress={handleResetPress}>
                  <Icon name={icons.REMOVE} /> {translate('ResetFilters')}
                </Button>
              ) : null}

              {data ? (
                <div className={styles.summary}>
                  {translate('BrowseSitesSummary', {
                    total: data.totalRecords.toLocaleString(),
                    page: data.page,
                    totalPages,
                  })}
                </div>
              ) : null}
            </div>
          </div>
        </div>

        {data && !error ? (
          <div className={styles.catalogBar}>
            <div className={styles.catalogText}>
              {isCatalog && catalog
                ? translate('SiteCatalogStatus', {
                    total: catalog.totalSites.toLocaleString(),
                    checked: catalog.checkedSites.toLocaleString(),
                    percent: checkedPercent,
                  })
                : translate('SiteCatalogBuilding')}
              {isCatalog && catalog?.lastListRefresh ? (
                <span className={styles.catalogUpdated}>
                  {translate('SiteCatalogUpdated', {
                    date: formatDate(catalog.lastListRefresh),
                  })}
                </span>
              ) : null}
            </div>

            {isCatalog ? (
              <div className={styles.progressTrack}>
                <div
                  className={styles.progressBar}
                  style={{ width: `${checkedPercent}%` }}
                />
              </div>
            ) : null}

            <Button
              className={styles.refreshButton}
              isDisabled={isRefreshing}
              onPress={handleRefreshPress}
            >
              <Icon name={icons.REFRESH} isSpinning={isRefreshing} />{' '}
              {translate('RefreshSiteCatalog')}
            </Button>
          </div>
        ) : null}

        {isFetching && !data ? <LoadingIndicator /> : null}

        {error ? (
          <div className={styles.message}>
            <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>
            <Button to="/settings/metadatasource" kind={kinds.PRIMARY}>
              {translate('MetadataSourceSettings')}
            </Button>
          </div>
        ) : null}

        {!error && data && !records.length ? (
          <div className={styles.message}>
            {query
              ? translate('CouldNotFindResults', { term: query })
              : translate('NoSitesMatchFilters')}
          </div>
        ) : null}

        {!error && records.length ? (
          <div className={styles.grid}>
            {records.map((site) => (
              <SiteCard
                key={site.tpdbId}
                site={site}
                isInLibrary={site.inLibrary || !!librarySlugs[site.tpdbId]}
                titleSlug={librarySlugs[site.tpdbId]}
                onCategoryPress={handleCategoryPress}
              />
            ))}
          </div>
        ) : null}

        {!error && data && totalPages > 1 ? (
          <div className={styles.pager}>
            <Button
              isDisabled={page <= 1 || isFetching}
              onPress={handlePreviousPress}
            >
              <Icon name={icons.PAGE_PREVIOUS} /> {translate('Previous')}
            </Button>

            <span>
              {page} / {totalPages}
            </span>

            <Button
              isDisabled={page >= totalPages || isFetching}
              onPress={handleNextPress}
            >
              {translate('Next')} <Icon name={icons.PAGE_NEXT} />
            </Button>
          </div>
        ) : null}
      </PageContentBody>
    </PageContent>
  );
}

export default BrowseSites;
