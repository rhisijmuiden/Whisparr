import { useQueryClient } from '@tanstack/react-query';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { inputTypes, kinds } from 'Helpers/Props';
import SettingsToolbar from 'Settings/SettingsToolbar';
import { InputChanged } from 'typings/inputs';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import Tpdb from './Tpdb';

type SiteMetadataProvider = 'automatic' | 'whisparr' | 'thePornDb';

interface MetadataSourceConfig {
  id: number;
  siteMetadataProvider: SiteMetadataProvider;
  tpdbApiKey: string;
  stashDbApiKey: string;
  stashDbUrl: string;
  metadataCacheMinutes: number;
  rejectDuplicateVideos: boolean;
  autoRemoveSmallerDuplicates: boolean;
}

interface CacheStatistics {
  enabled: boolean;
  lifetimeMinutes: number;
  entries: number;
  maxEntries: number;
  hits: number;
  misses: number;
  hitRate: number;
}

type EditableConfig = Omit<MetadataSourceConfig, 'id'>;

const PATH = '/config/metadatasource';
const CACHE_PATH = `${PATH}/cache`;

const EMPTY: EditableConfig = {
  siteMetadataProvider: 'automatic',
  tpdbApiKey: '',
  stashDbApiKey: '',
  stashDbUrl: 'https://stashdb.org/graphql',
  metadataCacheMinutes: 60,
  rejectDuplicateVideos: true,
  autoRemoveSmallerDuplicates: false,
};

function toEditable(data?: MetadataSourceConfig): EditableConfig {
  if (!data) {
    return EMPTY;
  }

  return {
    siteMetadataProvider:
      data.siteMetadataProvider ?? EMPTY.siteMetadataProvider,
    tpdbApiKey: data.tpdbApiKey ?? '',
    stashDbApiKey: data.stashDbApiKey ?? '',
    stashDbUrl: data.stashDbUrl ?? EMPTY.stashDbUrl,
    metadataCacheMinutes: data.metadataCacheMinutes ?? 60,
    rejectDuplicateVideos: data.rejectDuplicateVideos ?? true,
    autoRemoveSmallerDuplicates: data.autoRemoveSmallerDuplicates ?? false,
  };
}

function MetadataSourceSettings() {
  const queryClient = useQueryClient();
  const { data, isFetching, error } = useApiQuery<MetadataSourceConfig>({
    path: PATH,
  });

  const cache = useApiQuery<CacheStatistics>({
    path: CACHE_PATH,
    queryOptions: { refetchInterval: 30 * 1000 },
  });

  const [values, setValues] = useState<EditableConfig>(EMPTY);

  useEffect(() => {
    setValues(toEditable(data));
  }, [data]);

  const hasPendingChanges = useMemo(() => {
    if (!data) {
      return false;
    }

    const saved = toEditable(data);

    return (Object.keys(saved) as (keyof EditableConfig)[]).some(
      (key) => saved[key] !== values[key]
    );
  }, [data, values]);

  const {
    mutate,
    isPending: isSaving,
    error: saveError,
  } = useApiMutation<unknown, MetadataSourceConfig>({
    path: `${PATH}/1`,
    method: 'PUT',
    mutationOptions: {
      onSuccess: () => {
        queryClient.invalidateQueries({ queryKey: [PATH] });
        queryClient.invalidateQueries({ queryKey: [CACHE_PATH] });
        queryClient.invalidateQueries({ queryKey: ['/sitebrowse'] });
        queryClient.invalidateQueries({ queryKey: ['/performer/search'] });
      },
    },
  });

  const testStashDb = useApiMutation<unknown, { url: string; apiKey: string }>({
    path: `${PATH}/stashdb/test`,
    method: 'POST',
  });

  const clearCache = useApiMutation<CacheStatistics, void>({
    path: CACHE_PATH,
    method: 'DELETE',
    mutationOptions: {
      onSuccess: () => {
        queryClient.invalidateQueries({ queryKey: [CACHE_PATH] });
      },
    },
  });

  const providerOptions = useMemo(
    () => [
      { key: 'automatic', value: translate('SiteMetadataProviderAutomatic') },
      { key: 'thePornDb', value: translate('SiteMetadataProviderThePornDb') },
      { key: 'whisparr', value: translate('SiteMetadataProviderWhisparr') },
    ],
    []
  );

  const needsTpdbKey =
    values.siteMetadataProvider !== 'whisparr' && !values.tpdbApiKey.trim();

  const handleInputChange = useCallback(
    ({ name, value }: InputChanged<string | number | boolean | null>) => {
      setValues((current) => ({ ...current, [name]: value ?? '' }));
    },
    []
  );

  const handleSavePress = useCallback(() => {
    mutate({
      id: 1,
      ...values,
      tpdbApiKey: values.tpdbApiKey.trim(),
      stashDbApiKey: values.stashDbApiKey.trim(),
      stashDbUrl: values.stashDbUrl.trim(),
      metadataCacheMinutes: Number(values.metadataCacheMinutes) || 0,
    });
  }, [mutate, values]);

  const handleTestStashDbPress = useCallback(() => {
    testStashDb.mutate({
      url: values.stashDbUrl.trim(),
      apiKey: values.stashDbApiKey.trim(),
    });
  }, [testStashDb, values]);

  const handleClearCachePress = useCallback(() => {
    clearCache.mutate();
  }, [clearCache]);

  return (
    <PageContent title={translate('MetadataSourceSettings')}>
      <SettingsToolbar
        isSaving={isSaving}
        hasPendingChanges={hasPendingChanges}
        onSavePress={handleSavePress}
      />

      <PageContentBody>
        <Tpdb />

        {isFetching && !data ? <LoadingIndicator /> : null}

        {error ? (
          <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>
        ) : null}

        {saveError ? (
          <Alert kind={kinds.DANGER}>{getErrorMessage(saveError)}</Alert>
        ) : null}

        {data ? (
          <Form id="metadataSourceSettings">
            <FieldSet legend={translate('SiteMetadataProviderLegend')}>
              <FormGroup>
                <FormLabel>{translate('SiteMetadataProvider')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.SELECT}
                  name="siteMetadataProvider"
                  value={values.siteMetadataProvider}
                  values={providerOptions}
                  helpText={translate('SiteMetadataProviderHelpText')}
                  onChange={handleInputChange}
                />
              </FormGroup>

              {needsTpdbKey ? (
                <Alert kind={kinds.WARNING}>
                  {translate(
                    values.siteMetadataProvider === 'thePornDb'
                      ? 'SiteMetadataProviderKeyRequired'
                      : 'SiteMetadataProviderKeyRecommended'
                  )}
                </Alert>
              ) : null}
            </FieldSet>

            <FieldSet legend={translate('TheTpdb')}>
              <FormGroup>
                <FormLabel>{translate('TpdbApiKey')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.PASSWORD}
                  name="tpdbApiKey"
                  value={values.tpdbApiKey}
                  helpText={translate('TpdbApiKeyHelpText')}
                  helpLink="https://theporndb.net/user/api-tokens"
                  onChange={handleInputChange}
                />
              </FormGroup>
            </FieldSet>

            <FieldSet legend="StashDB">
              <Alert kind={kinds.INFO}>{translate('StashDbInfo')}</Alert>

              <FormGroup>
                <FormLabel>{translate('StashDbApiKey')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.PASSWORD}
                  name="stashDbApiKey"
                  value={values.stashDbApiKey}
                  helpText={translate('StashDbApiKeyHelpText')}
                  helpLink="https://stashdb.org/users"
                  onChange={handleInputChange}
                />
              </FormGroup>

              <FormGroup advancedSettings={true} isAdvanced={true}>
                <FormLabel>{translate('StashDbUrl')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.TEXT}
                  name="stashDbUrl"
                  value={values.stashDbUrl}
                  helpText={translate('StashDbUrlHelpText')}
                  onChange={handleInputChange}
                />
              </FormGroup>

              <FormGroup>
                <FormLabel> </FormLabel>
                <SpinnerButton
                  kind={kinds.PRIMARY}
                  isSpinning={testStashDb.isPending}
                  isDisabled={!values.stashDbApiKey.trim()}
                  onPress={handleTestStashDbPress}
                >
                  {translate('Test')}
                </SpinnerButton>
              </FormGroup>

              {testStashDb.isSuccess ? (
                <Alert kind={kinds.SUCCESS}>
                  {translate('StashDbTestSuccess')}
                </Alert>
              ) : null}

              {testStashDb.error ? (
                <Alert kind={kinds.DANGER}>
                  {getErrorMessage(testStashDb.error)}
                </Alert>
              ) : null}
            </FieldSet>

            <FieldSet legend={translate('MetadataCache')}>
              <FormGroup>
                <FormLabel>{translate('MetadataCacheMinutes')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.NUMBER}
                  name="metadataCacheMinutes"
                  value={values.metadataCacheMinutes}
                  min={0}
                  max={10080}
                  unit={translate('FormatAgeMinutes')}
                  helpText={translate('MetadataCacheMinutesHelpText')}
                  onChange={handleInputChange}
                />
              </FormGroup>

              {cache.data ? (
                <Alert kind={cache.data.enabled ? kinds.INFO : kinds.WARNING}>
                  {cache.data.enabled
                    ? translate('MetadataCacheStatistics', {
                        entries: cache.data.entries,
                        hits: cache.data.hits,
                        misses: cache.data.misses,
                        hitRate: cache.data.hitRate,
                      })
                    : translate('MetadataCacheDisabled')}
                </Alert>
              ) : null}

              <FormGroup>
                <FormLabel> </FormLabel>
                <SpinnerButton
                  kind={kinds.DEFAULT}
                  isSpinning={clearCache.isPending}
                  onPress={handleClearCachePress}
                >
                  {translate('ClearMetadataCache')}
                </SpinnerButton>
              </FormGroup>
            </FieldSet>

            <FieldSet legend={translate('Duplicates')}>
              <FormGroup>
                <FormLabel>{translate('RejectDuplicateVideos')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.CHECK}
                  name="rejectDuplicateVideos"
                  value={values.rejectDuplicateVideos}
                  helpText={translate('RejectDuplicateVideosHelpText')}
                  onChange={handleInputChange}
                />
              </FormGroup>

              <FormGroup>
                <FormLabel>
                  {translate('AutoRemoveSmallerDuplicates')}
                </FormLabel>

                <FormInputGroup
                  type={inputTypes.CHECK}
                  name="autoRemoveSmallerDuplicates"
                  value={values.autoRemoveSmallerDuplicates}
                  helpText={translate('AutoRemoveSmallerDuplicatesHelpText')}
                  onChange={handleInputChange}
                />
              </FormGroup>
            </FieldSet>
          </Form>
        ) : null}
      </PageContentBody>
    </PageContent>
  );
}

export default MetadataSourceSettings;
