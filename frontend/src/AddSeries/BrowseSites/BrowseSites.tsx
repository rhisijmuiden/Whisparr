import React, { useCallback, useMemo, useState } from 'react';
import { useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import CheckInput from 'Components/Form/CheckInput';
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
import { icons, kinds } from 'Helpers/Props';
import { InputChanged } from 'typings/inputs';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import styles from './BrowseSites.css';

const PAGE_SIZE = 48;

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
}

interface BrowseSitesPage {
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
  records: BrowseSite[];
}

function SiteCard({
  site,
  isInLibrary,
  titleSlug,
}: {
  site: BrowseSite;
  isInLibrary: boolean;
  titleSlug?: string;
}) {
  const [logoFailed, setLogoFailed] = useState(false);
  const image = site.logo || site.poster || site.favicon;

  const handleLogoError = useCallback(() => {
    setLogoFailed(true);
  }, []);

  return (
    <div className={styles.card}>
      <div className={styles.logoContainer}>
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

function BrowseSites() {
  const [term, setTerm] = useState('');
  const [page, setPage] = useState(1);
  const [hideInLibrary, setHideInLibrary] = useState(false);
  const query = useDebounce(term.trim(), 400);

  const series = useSelector((state: AppState) => state.series.items);

  const librarySlugs = useMemo(() => {
    return series.reduce<Record<number, string>>((acc, s) => {
      acc[s.tvdbId] = s.titleSlug;
      return acc;
    }, {});
  }, [series]);

  const { data, isFetching, error } = useApiQuery<BrowseSitesPage>({
    path: '/sitebrowse',
    queryParams: {
      term: query,
      page,
      pageSize: PAGE_SIZE,
    },
    queryOptions: {
      placeholderData: (previous) => previous,
      staleTime: 5 * 60 * 1000,
    },
  });

  const handleTermChange = useCallback(({ value }: InputChanged<string>) => {
    setTerm(value);
    setPage(1);
  }, []);

  const handleClearPress = useCallback(() => {
    setTerm('');
    setPage(1);
  }, []);

  const handleHideInLibraryChange = useCallback(
    ({ value }: InputChanged<boolean>) => {
      setHideInLibrary(value);
    },
    []
  );

  const handlePreviousPress = useCallback(() => {
    setPage((p) => Math.max(1, p - 1));
  }, []);

  const handleNextPress = useCallback(() => {
    setPage((p) => p + 1);
  }, []);

  const records = useMemo(() => {
    const all = data?.records ?? [];

    return hideInLibrary
      ? all.filter((s) => !s.inLibrary && !librarySlugs[s.tpdbId])
      : all;
  }, [data, hideInLibrary, librarySlugs]);

  const totalPages = data?.totalPages ?? 1;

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

        <div className={styles.options}>
          <CheckInput
            containerClassName={styles.hideInLibrary}
            name="hideInLibrary"
            value={hideInLibrary}
            helpText={translate('HideSitesInLibrary')}
            onChange={handleHideInLibraryChange}
          />

          {data ? (
            <div className={styles.summary}>
              {translate('BrowseSitesSummary', {
                total: data.totalRecords,
                page: data.page,
                totalPages,
              })}
            </div>
          ) : null}
        </div>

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
            {translate('CouldNotFindResults', { term: query })}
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
