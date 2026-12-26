import React, {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
} from 'react';
import { useDispatch, useSelector } from 'react-redux';
import { AddSeries } from 'App/State/AddSeriesAppState';
import Alert from 'Components/Alert';
import SelectInput, { SelectInputOption } from 'Components/Form/SelectInput';
import TextInput from 'Components/Form/TextInput';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import useDebounce from 'Helpers/Hooks/useDebounce';
import useQueryParams from 'Helpers/Hooks/useQueryParams';
import { icons, kinds } from 'Helpers/Props';
import { setAddSeriesDefault } from 'Store/Actions/addSeriesActions';
import createAllSitesSelector from 'Store/Selectors/createAllSitesSelector';
import { InputChanged } from 'typings/inputs';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import AddNewSeriesSearchResult from './AddNewSeriesSearchResult';
import styles from './AddNewSeries.css';

type StatusFilter = '' | 'continuing' | 'ended';

function countValues(values: string[]) {
  const counts = new Map<string, number>();

  values.forEach((v) => counts.set(v, (counts.get(v) ?? 0) + 1));

  return [...counts.entries()].sort(
    (a, b) => b[1] - a[1] || a[0].localeCompare(b[0])
  );
}

interface AddNewSeriesProps {
  defaultSeriesType?: string;
}

function AddNewSeries({ defaultSeriesType }: AddNewSeriesProps) {
  const { term: initialTerm = '' } = useQueryParams<{ term: string }>();
  const dispatch = useDispatch();

  useEffect(() => {
    if (defaultSeriesType) {
      dispatch(setAddSeriesDefault({ seriesType: defaultSeriesType }));
    }
  }, [defaultSeriesType, dispatch]);

  const seriesCount = useSelector(createAllSitesSelector()).length;

  const [term, setTerm] = useState(initialTerm);
  const searchInputRef = useRef<HTMLInputElement>(null);
  const [isFetching, setIsFetching] = useState(false);
  const query = useDebounce(term, term ? 300 : 0);

  const handleSearchInputChange = useCallback(
    ({ value }: InputChanged<string>) => {
      setTerm(value);
      setIsFetching(!!value.trim());
    },
    []
  );

  const handleClearSeriesLookupPress = useCallback(() => {
    setTerm('');
    setIsFetching(false);
    searchInputRef.current?.focus();
  }, []);

  const {
    isFetching: isFetchingApi,
    error,
    data = [],
  } = useApiQuery<AddSeries[]>({
    path: `/series/lookup?term=${query}`,
    queryOptions: {
      enabled: !!query,
    },
  });

  useEffect(() => {
    setIsFetching(isFetchingApi);
  }, [isFetchingApi]);

  useEffect(() => {
    setTerm(initialTerm);
  }, [initialTerm]);

  const [language, setLanguage] = useState('');
  const [category, setCategory] = useState('');
  const [status, setStatus] = useState<StatusFilter>('');

  const languageOptions = useMemo<SelectInputOption[]>(
    () => [
      { key: '', value: translate('AllLanguages') },
      ...countValues(
        data
          .map((s) => s.originalLanguage?.name)
          .filter((n): n is string => !!n)
      ).map(([name, count]) => ({ key: name, value: `${name} (${count})` })),
    ],
    [data]
  );

  const categoryOptions = useMemo<SelectInputOption[]>(
    () => [
      { key: '', value: translate('AllCategories') },
      ...countValues(data.flatMap((s) => s.genres ?? [])).map(
        ([name, count]) => ({ key: name, value: `${name} (${count})` })
      ),
    ],
    [data]
  );

  const statusOptions = useMemo<SelectInputOption[]>(
    () => [
      { key: '', value: translate('All') },
      { key: 'continuing', value: translate('SiteStatusActive') },
      { key: 'ended', value: translate('SiteStatusEnded') },
    ],
    []
  );

  const results = useMemo(
    () =>
      data.filter(
        (s) =>
          (!language || s.originalLanguage?.name === language) &&
          (!category || (s.genres ?? []).includes(category)) &&
          (!status || (status === 'ended') === s.ended)
      ),
    [data, language, category, status]
  );

  const hasFilters = !!language || !!category || !!status;

  const handleFilterChange = useCallback(
    ({ name, value }: InputChanged<string>) => {
      if (name === 'language') {
        setLanguage(value);
      } else if (name === 'category') {
        setCategory(value);
      } else {
        setStatus(value as StatusFilter);
      }
    },
    []
  );

  const handleResetFiltersPress = useCallback(() => {
    setLanguage('');
    setCategory('');
    setStatus('');
  }, []);

  return (
    <PageContent title={translate('AddNewSite')}>
      <PageContentBody>
        <div className={styles.searchContainer}>
          <div className={styles.searchIconContainer}>
            <Icon name={icons.SEARCH} size={20} />
          </div>

          <TextInput
            ref={searchInputRef}
            className={styles.searchInput}
            name="seriesLookup"
            value={term}
            placeholder="eg. Brazzers, tpdb:####"
            autoFocus={true}
            onChange={handleSearchInputChange}
          />

          <Button
            className={styles.clearLookupButton}
            onPress={handleClearSeriesLookupPress}
          >
            <Icon name={icons.REMOVE} size={20} />
          </Button>
        </div>

        {isFetching ? <LoadingIndicator /> : null}

        {!isFetching && !!error ? (
          <div className={styles.message}>
            <div className={styles.helpText}>
              {translate('AddNewSiteError')}
            </div>

            <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>
          </div>
        ) : null}

        {!isFetching && !error && data.length > 1 ? (
          <div className={styles.filterBar}>
            <label className={styles.filter}>
              <span className={styles.filterLabel}>
                {translate('Language')}
              </span>
              <SelectInput
                name="language"
                value={language}
                values={languageOptions}
                onChange={handleFilterChange}
              />
            </label>

            <label className={styles.filter}>
              <span className={styles.filterLabel}>
                {translate('Category')}
              </span>
              <SelectInput
                name="category"
                value={category}
                values={categoryOptions}
                onChange={handleFilterChange}
              />
            </label>

            <label className={styles.filter}>
              <span className={styles.filterLabel}>{translate('Status')}</span>
              <SelectInput
                name="status"
                value={status}
                values={statusOptions}
                onChange={handleFilterChange}
              />
            </label>

            <div className={styles.filterSummary}>
              {translate('FilteredResults', {
                shown: results.length,
                total: data.length,
              })}
              {hasFilters ? (
                <Button onPress={handleResetFiltersPress}>
                  <Icon name={icons.REMOVE} /> {translate('ResetFilters')}
                </Button>
              ) : null}
            </div>
          </div>
        ) : null}

        {!isFetching && !error && !!data.length && !results.length ? (
          <div className={styles.message}>
            {translate('NoSitesMatchFilters')}
          </div>
        ) : null}

        {!isFetching && !error && !!results.length ? (
          <div className={styles.searchResults}>
            {results.map((item) => {
              return <AddNewSeriesSearchResult key={item.tvdbId} {...item} />;
            })}
          </div>
        ) : null}

        {!isFetching && !error && !data.length && term ? (
          <div className={styles.message}>
            <div className={styles.noResults}>
              {translate('CouldNotFindResults', { term })}
            </div>
            <div>{translate('SearchByTpdbId')}</div>
            <div>
              <Link to="https://wiki.servarr.com/whisparr/faq#why-cant-i-add-a-new-site-when-i-know-the-tpdb-id">
                {translate('WhyCantIFindMySite')}
              </Link>
            </div>
          </div>
        ) : null}

        {term ? null : (
          <div className={styles.message}>
            <div className={styles.helpText}>
              {translate('AddNewSiteHelpText')}
            </div>
            <div>{translate('SearchByTpdbId')}</div>
          </div>
        )}

        {!term && !seriesCount ? (
          <div className={styles.message}>
            <div className={styles.noSeriesText}>
              {translate('NoSitesHaveBeenAdded')}
            </div>
            <div>
              <Button to="/add/import" kind={kinds.PRIMARY}>
                {translate('ImportExistingSites')}
              </Button>
            </div>
          </div>
        ) : null}

        <div />
      </PageContentBody>
    </PageContent>
  );
}

export default AddNewSeries;
