import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import Alert from 'Components/Alert';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import useDebounce from 'Helpers/Hooks/useDebounce';
import { icons, inputTypes, kinds, sizes } from 'Helpers/Props';
import useSeries from 'Series/useSeries';
import { fetchRootFolders } from 'Store/Actions/rootFolderActions';
import createRootFoldersSelector from 'Store/Selectors/createRootFoldersSelector';
import { InputChanged } from 'typings/inputs';
import { ApiError } from 'Utilities/Fetch/fetchJson';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import styles from './MoveSiteFolderModalContent.css';

export interface SiteFolderMovePreview {
  seriesId: number;
  title: string;
  sourcePath: string;
  sourceExists: boolean;
  sourceSize: number;
  sourceFileCount: number;
  currentRootFolderPath?: string;
  isInRootFolder: boolean;
  suggestedFolderName: string;
  destinationRootFolderPath?: string;
  folderName: string;
  destinationPath?: string;
  destinationExists: boolean;
  sameVolume: boolean;
  availableSpace?: number;
  problems: string[];
  warnings: string[];
  canMove: boolean;
}

interface SiteFolderMoveResponse {
  preview: SiteFolderMovePreview;
  commandId?: number;
}

export interface MoveSiteFolderModalContentProps {
  seriesId: number;
  onModalClose: () => void;
}

const PROBLEM_KEYS: Record<string, string> = {
  SourceMissing: 'MoveSiteFolderProblemSourceMissing',
  RootFolderMissing: 'MoveSiteFolderProblemRootFolderMissing',
  RootFolderNotFound: 'MoveSiteFolderProblemRootFolderNotFound',
  InvalidFolderName: 'MoveSiteFolderProblemInvalidFolderName',
  SamePath: 'MoveSiteFolderProblemSamePath',
  DestinationInsideSource: 'MoveSiteFolderProblemDestinationInsideSource',
  DestinationNotEmpty: 'MoveSiteFolderProblemDestinationNotEmpty',
  DestinationUsedByOtherSite: 'MoveSiteFolderProblemDestinationUsedByOtherSite',
  NotEnoughSpace: 'MoveSiteFolderProblemNotEnoughSpace',
  MoveAlreadyQueued: 'MoveSiteFolderProblemMoveAlreadyQueued',
};

export function problemText(code: string) {
  const key = PROBLEM_KEYS[code];

  return key ? translate(key) : code;
}

function sourceMeta(data?: SiteFolderMovePreview) {
  if (!data) {
    return '\u00a0';
  }

  if (!data.sourceExists) {
    return translate('MoveSiteFolderProblemSourceMissing');
  }

  return translate('MoveSiteFolderFilesSize', {
    count: data.sourceFileCount,
    size: formatBytes(data.sourceSize),
  });
}

function destinationMeta(data?: SiteFolderMovePreview) {
  if (!data || !data.destinationPath) {
    return '\u00a0';
  }

  if (data.sameVolume) {
    return translate('MoveSiteFolderSameVolume');
  }

  if (data.availableSpace == null) {
    return translate('MoveSiteFolderOtherVolume');
  }

  return translate('MoveSiteFolderOtherVolumeFreeSpace', {
    freeSpace: formatBytes(data.availableSpace),
  });
}

function MoveSiteFolderModalContent({
  seriesId,
  onModalClose,
}: MoveSiteFolderModalContentProps) {
  const dispatch = useDispatch();
  const { title, path } = useSeries(seriesId)!;
  const rootFolders = useSelector(createRootFoldersSelector());

  const [rootFolderPath, setRootFolderPath] = useState<string>('');
  const [folderName, setFolderName] = useState<string>('');
  const [moveFiles, setMoveFiles] = useState(true);
  const [submitError, setSubmitError] = useState<string[] | null>(null);

  useEffect(() => {
    if (!rootFolders.isPopulated && !rootFolders.isFetching) {
      dispatch(fetchRootFolders());
    }
  }, [rootFolders.isPopulated, rootFolders.isFetching, dispatch]);

  // Preselect the root folder the site is in, or the first one when it is outside all of them.
  useEffect(() => {
    if (rootFolderPath || !rootFolders.items.length) {
      return;
    }

    const lowerPath = path.toLowerCase();
    const current = rootFolders.items.find((r) =>
      lowerPath.startsWith(r.path.toLowerCase())
    );

    setRootFolderPath((current ?? rootFolders.items[0]).path);
  }, [rootFolderPath, rootFolders.items, path]);

  const debouncedFolderName = useDebounce(folderName, 300);

  const queryParams = useMemo(
    () => ({
      rootFolderPath,
      folderName: debouncedFolderName,
    }),
    [rootFolderPath, debouncedFolderName]
  );

  const { data, isFetching, error } = useApiQuery<SiteFolderMovePreview>({
    path: `/series/move/${seriesId}`,
    queryParams,
    queryOptions: {
      enabled: !!rootFolderPath,
      gcTime: 0,
    },
  });

  useEffect(() => {
    if (data && !folderName) {
      setFolderName(data.folderName || data.suggestedFolderName);
    }
  }, [data, folderName]);

  const { mutate, isPending } = useApiMutation<
    SiteFolderMoveResponse,
    { rootFolderPath: string; folderName: string; moveFiles: boolean }
  >({
    path: `/series/move/${seriesId}`,
    method: 'POST',
    mutationOptions: {
      onSuccess: () => {
        onModalClose();
      },
      onError: (err: ApiError) => {
        const body = err.statusBody as unknown as
          | SiteFolderMoveResponse
          | undefined;

        setSubmitError(body?.preview?.problems ?? [err.message]);
      },
    },
  });

  const handleRootFolderChange = useCallback(({ value }: InputChanged) => {
    setSubmitError(null);
    setRootFolderPath(value as string);
  }, []);

  const handleFolderNameChange = useCallback(({ value }: InputChanged) => {
    setSubmitError(null);
    setFolderName(value as string);
  }, []);

  const handleMoveFilesChange = useCallback(({ value }: InputChanged) => {
    setMoveFiles(value as boolean);
  }, []);

  const handleUseSuggestedPress = useCallback(() => {
    if (data) {
      setFolderName(data.suggestedFolderName);
    }
  }, [data]);

  const handleMovePress = useCallback(() => {
    setSubmitError(null);
    mutate({ rootFolderPath, folderName, moveFiles });
  }, [rootFolderPath, folderName, moveFiles, mutate]);

  const isStale = folderName !== debouncedFolderName || isFetching;
  const problems = submitError ?? data?.problems ?? [];
  const canMove = !!data && data.canMove && !isStale && !submitError;

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>
        {translate('MoveSiteFolderModalHeader', { title })}
      </ModalHeader>

      <ModalBody>
        {data && !data.isInRootFolder ? (
          <Alert kind={kinds.WARNING}>
            {translate('MoveSiteFolderOutsideRootFolder')}
          </Alert>
        ) : null}

        <div className={styles.flow}>
          <div className={styles.card}>
            <div className={styles.cardLabel}>
              <Icon name={icons.FOLDER} /> {translate('MoveSiteFolderFrom')}
            </div>
            <div className={styles.path}>{path}</div>
            <div className={styles.meta}>{sourceMeta(data)}</div>
          </div>

          <div className={styles.arrow}>
            <Icon name={icons.ARROW_RIGHT} size={24} />
          </div>

          <div className={styles.card}>
            <div className={styles.cardLabel}>
              <Icon name={icons.FOLDER_OPEN} /> {translate('MoveSiteFolderTo')}
            </div>
            <div className={styles.path}>{data?.destinationPath ?? '—'}</div>
            <div className={styles.meta}>{destinationMeta(data)}</div>
          </div>
        </div>

        <Form>
          <FormGroup size={sizes.MEDIUM}>
            <FormLabel>{translate('RootFolder')}</FormLabel>

            <FormInputGroup
              type={inputTypes.ROOT_FOLDER_SELECT}
              name="rootFolderPath"
              value={rootFolderPath}
              helpText={translate('MoveSiteFolderRootFolderHelpText')}
              onChange={handleRootFolderChange}
            />
          </FormGroup>

          <FormGroup size={sizes.MEDIUM}>
            <FormLabel>{translate('MoveSiteFolderFolderName')}</FormLabel>

            <FormInputGroup
              type={inputTypes.TEXT}
              name="folderName"
              value={folderName}
              helpText={
                data
                  ? translate('MoveSiteFolderFolderNameHelpText', {
                      suggested: data.suggestedFolderName,
                    })
                  : undefined
              }
              onChange={handleFolderNameChange}
            />
          </FormGroup>

          <FormGroup size={sizes.MEDIUM}>
            <FormLabel>{translate('MoveSiteFolderMoveFiles')}</FormLabel>

            <FormInputGroup
              type={inputTypes.CHECK}
              name="moveFiles"
              value={moveFiles}
              helpText={
                moveFiles
                  ? translate('MoveSiteFolderMoveFilesHelpText')
                  : translate('MoveSiteFolderPathOnlyHelpText')
              }
              onChange={handleMoveFilesChange}
            />
          </FormGroup>
        </Form>

        {error ? (
          <Alert kind={kinds.DANGER}>
            {translate('MoveSiteFolderPreviewError')}
          </Alert>
        ) : null}

        {problems.length && !isStale ? (
          <Alert kind={kinds.DANGER}>
            <ul className={styles.list}>
              {problems.map((p) => (
                <li key={p}>{problemText(p)}</li>
              ))}
            </ul>
          </Alert>
        ) : null}

        {data?.warnings.length && !isStale ? (
          <Alert kind={kinds.INFO}>
            <ul className={styles.list}>
              {data.warnings.map((p) => (
                <li key={p}>{problemText(p)}</li>
              ))}
            </ul>
          </Alert>
        ) : null}

        {isFetching && !data ? <LoadingIndicator /> : null}
      </ModalBody>

      <ModalFooter>
        {data && folderName !== data.suggestedFolderName ? (
          <Button
            className={styles.leftButton}
            onPress={handleUseSuggestedPress}
          >
            {translate('MoveSiteFolderUseSuggested')}
          </Button>
        ) : null}

        <Button onPress={onModalClose}>{translate('Cancel')}</Button>

        <SpinnerButton
          kind={kinds.PRIMARY}
          isSpinning={isPending}
          isDisabled={!canMove}
          onPress={handleMovePress}
        >
          {moveFiles
            ? translate('MoveSiteFolderMove')
            : translate('MoveSiteFolderChangePath')}
        </SpinnerButton>
      </ModalFooter>
    </ModalContent>
  );
}

export default MoveSiteFolderModalContent;
