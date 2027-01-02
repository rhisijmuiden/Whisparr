import { useQueryClient } from '@tanstack/react-query';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import TextInput from 'Components/Form/TextInput';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import useDebounce from 'Helpers/Hooks/useDebounce';
import { icons, inputTypes, kinds } from 'Helpers/Props';
import { fetchRootFolders } from 'Store/Actions/rootFolderActions';
import { InputChanged } from 'typings/inputs';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import PerformerSiteCleanup from './PerformerSiteCleanup';
import styles from './FollowedPerformers.css';

interface PerformerSearchResult {
  id: string;
  name: string;
  image?: string;
  disambiguation?: string;
  sceneCount?: number;
  followId?: number;
}

interface FollowedPerformer {
  id: number;
  performerId: string;
  name: string;
  image?: string;
  enabled: boolean;
  searchForMissingEpisodes: boolean;
  rootFolderPath: string;
  qualityProfileId: number;
  lastSync?: string;
  hasFailures: boolean;
  seriesId?: number;
  titleSlug?: string;
  path?: string;
  sceneCount: number;
  sceneFileCount: number;
}

interface FollowRequest {
  performerId: string;
  name: string;
  image?: string;
  rootFolderPath: string;
  qualityProfileId: number;
  searchForMissingEpisodes: boolean;
}

const FOLLOWED_PATH = '/performer/follow';

function getInitials(name: string) {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0]?.toUpperCase())
    .join('');
}

function PerformerPhoto({
  name,
  image,
  isFollowed,
}: {
  name: string;
  image?: string;
  isFollowed: boolean;
}) {
  const [failed, setFailed] = useState(false);

  const handleError = useCallback(() => {
    setFailed(true);
  }, []);

  return (
    <div className={styles.photo}>
      {image && !failed ? (
        <img
          src={image}
          alt={name}
          loading="lazy"
          referrerPolicy="no-referrer"
          onError={handleError}
        />
      ) : (
        <div className={styles.initials}>{getInitials(name)}</div>
      )}

      {isFollowed ? (
        <span className={styles.followedBadge}>{translate('Following')}</span>
      ) : null}
    </div>
  );
}

function PerformerFolderLink({
  titleSlug,
  children,
}: {
  titleSlug?: string;
  children: React.ReactNode;
}) {
  if (!titleSlug) {
    return <>{children}</>;
  }

  return <Link to={`/site/${titleSlug}`}>{children}</Link>;
}

function FollowedPerformers() {
  const dispatch = useDispatch();
  const queryClient = useQueryClient();

  const qualityProfiles = useSelector(
    (state: AppState) => state.settings.qualityProfiles.items
  );
  const rootFolders = useSelector((state: AppState) => state.rootFolders.items);

  const [term, setTerm] = useState('');
  const query = useDebounce(term.trim(), 400);
  const [rootFolderPath, setRootFolderPath] = useState('');
  const [qualityProfileId, setQualityProfileId] = useState(0);
  const [searchForMissing, setSearchForMissing] = useState(true);
  const [pendingId, setPendingId] = useState<string | number | null>(null);

  useEffect(() => {
    dispatch(fetchRootFolders());
  }, [dispatch]);

  useEffect(() => {
    if (!rootFolderPath && rootFolders.length) {
      setRootFolderPath(rootFolders[0].path);
    }
  }, [rootFolders, rootFolderPath]);

  useEffect(() => {
    if (!qualityProfileId && qualityProfiles.length) {
      setQualityProfileId(qualityProfiles[0].id);
    }
  }, [qualityProfiles, qualityProfileId]);

  const followed = useApiQuery<FollowedPerformer[]>({
    path: FOLLOWED_PATH,
  });

  const search = useApiQuery<PerformerSearchResult[]>({
    path: '/performer/search',
    queryParams: { term: query },
    queryOptions: {
      enabled: query.length >= 2,
      staleTime: 5 * 60 * 1000,
    },
  });

  const refresh = useCallback(() => {
    queryClient.invalidateQueries({ queryKey: [FOLLOWED_PATH] });
    queryClient.invalidateQueries({ queryKey: ['/performer/search'] });
  }, [queryClient]);

  const followMutation = useApiMutation<FollowedPerformer, FollowRequest>({
    path: FOLLOWED_PATH,
    method: 'POST',
    mutationOptions: {
      onSettled: () => {
        setPendingId(null);
        refresh();
      },
    },
  });

  const syncMutation = useApiMutation<unknown, void>({
    path: `${FOLLOWED_PATH}/sync`,
    method: 'POST',
  });

  const [unfollowError, setUnfollowError] = useState<string | null>(null);

  const handleUnfollow = useCallback(
    async (id: number) => {
      setPendingId(id);
      setUnfollowError(null);

      try {
        const response = await fetch(
          `${window.Whisparr.urlBase}/api/v3${FOLLOWED_PATH}/${id}`,
          {
            method: 'DELETE',
            headers: {
              'X-Api-Key': window.Whisparr.apiKey,
              'X-Whisparr-Client': 'Whisparr',
            },
          }
        );

        if (!response.ok) {
          setUnfollowError(response.statusText);
        }
      } finally {
        setPendingId(null);
        refresh();
      }
    },
    [refresh]
  );

  const handleFollow = useCallback(
    (performer: PerformerSearchResult) => {
      setPendingId(performer.id);
      followMutation.mutate({
        performerId: performer.id,
        name: performer.name,
        image: performer.image,
        rootFolderPath,
        qualityProfileId,
        searchForMissingEpisodes: searchForMissing,
      });
    },
    [followMutation, rootFolderPath, qualityProfileId, searchForMissing]
  );

  const handleTermChange = useCallback(({ value }: InputChanged<string>) => {
    setTerm(value);
  }, []);

  const handleRootFolderChange = useCallback(
    ({ value }: InputChanged<string>) => {
      setRootFolderPath(value);
    },
    []
  );

  const handleQualityProfileChange = useCallback(
    ({ value }: { value: string | number }) => {
      setQualityProfileId(Number(value));
    },
    []
  );

  const handleSearchForMissingChange = useCallback(
    ({ value }: InputChanged<boolean>) => {
      setSearchForMissing(value);
    },
    []
  );

  const handleSyncPress = useCallback(() => {
    syncMutation.mutate();
  }, [syncMutation]);

  const followedItems = useMemo(() => followed.data ?? [], [followed.data]);

  return (
    <PageContent title={translate('FollowedPerformers')}>
      <PageToolbar>
        <PageToolbarSection>
          <PageToolbarButton
            label={translate('SyncNow')}
            iconName={icons.REFRESH}
            isSpinning={syncMutation.isPending}
            isDisabled={!followedItems.length}
            onPress={handleSyncPress}
          />
        </PageToolbarSection>
      </PageToolbar>

      <PageContentBody>
        <Alert kind={kinds.INFO}>{translate('FollowedPerformersInfo')}</Alert>

        <section className={styles.section}>
          <div className={styles.sectionHeader}>
            <h2 className={styles.sectionTitle}>
              {translate('FollowedPerformers')} ({followedItems.length})
            </h2>
          </div>

          {followed.isFetching && !followed.data ? <LoadingIndicator /> : null}

          {followed.error ? (
            <Alert kind={kinds.DANGER}>{getErrorMessage(followed.error)}</Alert>
          ) : null}

          {unfollowError ? (
            <Alert kind={kinds.DANGER}>{unfollowError}</Alert>
          ) : null}

          {followed.data && !followedItems.length ? (
            <div className={styles.message}>
              {translate('NoFollowedPerformers')}
            </div>
          ) : null}

          {followedItems.length ? (
            <div className={styles.grid}>
              {followedItems.map((performer) => (
                <div key={performer.id} className={styles.card}>
                  <PerformerFolderLink titleSlug={performer.titleSlug}>
                    <PerformerPhoto
                      name={performer.name}
                      image={performer.image}
                      isFollowed={true}
                    />
                  </PerformerFolderLink>

                  <div className={styles.body}>
                    <div className={styles.name}>
                      <PerformerFolderLink titleSlug={performer.titleSlug}>
                        {performer.name}
                      </PerformerFolderLink>
                    </div>

                    <div className={styles.meta} title={performer.path}>
                      {performer.seriesId
                        ? translate('PerformerSceneProgress', {
                            fileCount: performer.sceneFileCount,
                            sceneCount: performer.sceneCount,
                          })
                        : translate('PerformerFolderPending')}
                    </div>

                    <div className={styles.meta}>
                      {performer.lastSync
                        ? translate('LastSyncedAt', {
                            date: new Date(performer.lastSync).toLocaleString(),
                          })
                        : translate('NotSyncedYet')}
                    </div>

                    {performer.hasFailures ? (
                      <div className={styles.failed}>
                        <Icon name={icons.WARNING} />{' '}
                        {translate('PerformerSyncFailing')}
                      </div>
                    ) : null}

                    <div className={styles.actions}>
                      <SpinnerButton
                        kind={kinds.DANGER}
                        isSpinning={pendingId === performer.id}
                        onPress={() => handleUnfollow(performer.id)}
                      >
                        {translate('Unfollow')}
                      </SpinnerButton>
                    </div>
                  </div>
                </div>
              ))}
            </div>
          ) : null}
        </section>

        <PerformerSiteCleanup onCleanedUp={refresh} />

        <section className={styles.section}>
          <div className={styles.sectionHeader}>
            <h2 className={styles.sectionTitle}>
              {translate('FollowAPerformer')}
            </h2>
          </div>

          <div className={styles.defaults}>
            <FormGroup>
              <FormLabel>{translate('RootFolder')}</FormLabel>
              <FormInputGroup
                type={inputTypes.ROOT_FOLDER_SELECT}
                name="rootFolderPath"
                value={rootFolderPath}
                onChange={handleRootFolderChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('QualityProfile')}</FormLabel>
              <FormInputGroup
                type={inputTypes.QUALITY_PROFILE_SELECT}
                name="qualityProfileId"
                value={qualityProfileId}
                onChange={handleQualityProfileChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>{translate('SearchForNewScenes')}</FormLabel>
              <FormInputGroup
                type={inputTypes.CHECK}
                name="searchForMissingEpisodes"
                value={searchForMissing}
                helpText={translate('SearchForNewScenesHelpText')}
                onChange={handleSearchForMissingChange}
              />
            </FormGroup>
          </div>
        </section>

        <div className={styles.searchContainer}>
          <div className={styles.searchIconContainer}>
            <Icon name={icons.SEARCH} size={20} />
          </div>

          <TextInput
            className={styles.searchInput}
            name="performerSearch"
            value={term}
            placeholder={translate('SearchPerformersPlaceholder')}
            onChange={handleTermChange}
          />
        </div>

        {followMutation.error ? (
          <Alert kind={kinds.DANGER}>
            {getErrorMessage(followMutation.error)}
          </Alert>
        ) : null}

        {search.isFetching ? <LoadingIndicator /> : null}

        {search.error ? (
          <div className={styles.message}>
            <Alert kind={kinds.DANGER}>{getErrorMessage(search.error)}</Alert>
            <Button to="/settings/metadatasource" kind={kinds.PRIMARY}>
              {translate('MetadataSourceSettings')}
            </Button>
          </div>
        ) : null}

        {query.length >= 2 && search.data && !search.data.length ? (
          <div className={styles.message}>
            {translate('CouldNotFindResults', { term: query })}
          </div>
        ) : null}

        {search.data?.length ? (
          <div className={styles.grid}>
            {search.data.map((performer) => (
              <div key={performer.id} className={styles.card}>
                <PerformerPhoto
                  name={performer.name}
                  image={performer.image}
                  isFollowed={!!performer.followId}
                />

                <div className={styles.body}>
                  <div className={styles.name}>{performer.name}</div>
                  {performer.disambiguation ? (
                    <div className={styles.meta}>
                      {performer.disambiguation}
                    </div>
                  ) : null}
                  {performer.sceneCount ? (
                    <div className={styles.meta}>
                      {translate('SceneCount', {
                        count: performer.sceneCount,
                      })}
                    </div>
                  ) : null}

                  <div className={styles.actions}>
                    {performer.followId ? (
                      <SpinnerButton
                        kind={kinds.DEFAULT}
                        isSpinning={pendingId === performer.followId}
                        onPress={() => handleUnfollow(performer.followId!)}
                      >
                        {translate('Unfollow')}
                      </SpinnerButton>
                    ) : (
                      <SpinnerButton
                        kind={kinds.PRIMARY}
                        isSpinning={pendingId === performer.id}
                        isDisabled={!rootFolderPath || !qualityProfileId}
                        onPress={() => handleFollow(performer)}
                      >
                        <Icon name={icons.HEART} /> {translate('Follow')}
                      </SpinnerButton>
                    )}
                  </div>
                </div>
              </div>
            ))}
          </div>
        ) : null}
      </PageContentBody>
    </PageContent>
  );
}

export default FollowedPerformers;
