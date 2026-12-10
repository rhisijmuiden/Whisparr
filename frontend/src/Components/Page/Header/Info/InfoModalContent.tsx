import classNames from 'classnames';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import * as commandNames from 'Commands/commandNames';
import Alert from 'Components/Alert';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { icons, inputTypes, kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import { InputChanged } from 'typings/inputs';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import {
  UpdateChannel,
  UpdateSettings,
  useCheckForUpdates,
  useSaveUpdateSettings,
  useUpdateStatus,
} from './useUpdateStatus';
import styles from './InfoModalContent.css';

interface InfoModalContentProps {
  onModalClose: () => void;
}

function formatDateTime(value?: string) {
  return value ? new Date(value).toLocaleString() : '';
}

function InfoModalContent({ onModalClose }: InfoModalContentProps) {
  const dispatch = useDispatch();
  const appVersion = useSelector((state: AppState) => state.app.version);
  const isInstalling = useSelector(
    createCommandExecutingSelector(commandNames.APPLICATION_UPDATE)
  );

  const { data: status, isFetching, error } = useUpdateStatus();
  const check = useCheckForUpdates();
  const save = useSaveUpdateSettings();

  const [settings, setSettings] = useState<UpdateSettings | null>(null);

  // Load the stored settings once, and check right away if nothing was checked yet
  // in this session so the screen always opens with an answer.
  useEffect(() => {
    if (status && !settings) {
      setSettings({
        channel: status.channel,
        updateAutomatically: status.updateAutomatically,
        githubOwnerRepo: status.githubOwnerRepo,
      });

      if (!status.lastChecked && !check.isPending) {
        check.mutate();
      }
    }
  }, [status, settings, check]);

  const hasChanges = useMemo(() => {
    if (!status || !settings) {
      return false;
    }

    return (
      status.channel !== settings.channel ||
      status.updateAutomatically !== settings.updateAutomatically ||
      status.githubOwnerRepo !== settings.githubOwnerRepo.trim()
    );
  }, [status, settings]);

  const channelOptions = useMemo(
    () => [
      { key: 'production', value: translate('UpdateChannelProduction') },
      { key: 'test', value: translate('UpdateChannelTest') },
    ],
    []
  );

  const handleInputChange = useCallback(
    ({ name, value }: InputChanged<string | boolean>) => {
      setSettings((current) =>
        current ? { ...current, [name]: value } : current
      );
    },
    []
  );

  const handleCheckPress = useCallback(() => {
    check.mutate();
  }, [check]);

  const handleSavePress = useCallback(() => {
    if (settings) {
      save.mutate({
        ...settings,
        githubOwnerRepo: settings.githubOwnerRepo.trim(),
      });
    }
  }, [save, settings]);

  const handleInstallPress = useCallback(() => {
    dispatch(executeCommand({ name: commandNames.APPLICATION_UPDATE }));
  }, [dispatch]);

  const isChecking = check.isPending || (isFetching && !status);
  const channel: UpdateChannel = status?.channel ?? 'production';

  let stateClass = styles.stateIdle;
  let stateIcon = icons.REFRESH;
  let stateTitle = translate('UpdateNotCheckedYet');

  if (status?.error) {
    stateClass = styles.stateError;
    stateIcon = icons.DANGER;
    stateTitle = translate('UpdateCheckFailed');
  } else if (status?.updateAvailable) {
    stateClass = styles.stateUpdate;
    stateIcon = icons.DOWNLOAD;
    stateTitle = translate('UpdateAvailableVersion', {
      version: status.latestVersion ?? '',
    });
  } else if (status?.lastChecked) {
    stateClass = styles.stateOk;
    stateIcon = icons.CHECK_CIRCLE;
    stateTitle = translate('OnLatestVersion');
  }

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{translate('Info')}</ModalHeader>

      <ModalBody>
        <div className={styles.hero}>
          <img
            className={styles.logo}
            src={`${window.Whisparr.urlBase}/Content/Images/logo.svg`}
            alt=""
          />

          <div className={styles.heroText}>
            <div className={styles.appName}>Whisparr</div>
            <div className={styles.version}>
              {translate('Version')} {status?.currentVersion ?? appVersion}
            </div>
          </div>

          <span
            className={classNames(
              styles.channelBadge,
              channel === 'test' ? styles.channelTest : styles.channelProduction
            )}
          >
            {channel === 'test'
              ? translate('UpdateChannelTest')
              : translate('UpdateChannelProduction')}
          </span>
        </div>

        {error ? (
          <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>
        ) : null}

        {!status && !error ? <LoadingIndicator /> : null}

        {status ? (
          <>
            <div className={classNames(styles.stateCard, stateClass)}>
              <div className={styles.stateIcon}>
                {isChecking ? (
                  <LoadingIndicator className={styles.stateSpinner} size={22} />
                ) : (
                  <Icon name={stateIcon} size={22} />
                )}
              </div>

              <div className={styles.stateText}>
                <div className={styles.stateTitle}>
                  {isChecking ? translate('CheckingForUpdates') : stateTitle}
                </div>
                <div className={styles.stateSub}>
                  {status.error ? status.error : null}
                  {!status.error && status.lastChecked
                    ? translate('LastCheckedAt', {
                        date: formatDateTime(status.lastChecked),
                      })
                    : null}
                </div>
              </div>

              <div className={styles.stateActions}>
                <SpinnerButton
                  kind={kinds.DEFAULT}
                  isSpinning={check.isPending}
                  onPress={handleCheckPress}
                >
                  {translate('CheckForUpdates')}
                </SpinnerButton>

                {status.updateAvailable && status.canInstall ? (
                  <SpinnerButton
                    kind={kinds.PRIMARY}
                    isSpinning={isInstalling}
                    onPress={handleInstallPress}
                  >
                    {translate('InstallUpdate')}
                  </SpinnerButton>
                ) : null}
              </div>
            </div>

            {status.updateAvailable && !status.canInstall ? (
              <Alert kind={kinds.WARNING}>
                {translate('UpdateInstalledExternally', {
                  mechanism: status.packageUpdateMechanism,
                })}
              </Alert>
            ) : null}

            {status.updateAvailable && status.latestChanges?.length ? (
              <div className={styles.changes}>
                <div className={styles.sectionTitle}>
                  {translate('WhatsNew')}
                </div>
                <pre className={styles.changesText}>
                  {status.latestChanges.join('\n').trim()}
                </pre>
              </div>
            ) : null}

            {settings ? (
              <div className={styles.settings}>
                <div className={styles.sectionTitle}>
                  {translate('UpdateSettings')}
                </div>

                <FormGroup>
                  <FormLabel>{translate('UpdateChannel')}</FormLabel>
                  <FormInputGroup
                    type={inputTypes.SELECT}
                    name="channel"
                    value={settings.channel}
                    values={channelOptions}
                    helpText={translate('UpdateChannelHelpText')}
                    onChange={handleInputChange}
                  />
                </FormGroup>

                <FormGroup>
                  <FormLabel>{translate('Automatic')}</FormLabel>
                  <FormInputGroup
                    type={inputTypes.CHECK}
                    name="updateAutomatically"
                    value={settings.updateAutomatically}
                    helpText={translate('UpdateAutomaticallyInfoHelpText')}
                    onChange={handleInputChange}
                  />
                </FormGroup>

                <FormGroup>
                  <FormLabel>{translate('UpdateSource')}</FormLabel>
                  <FormInputGroup
                    type={inputTypes.TEXT}
                    name="githubOwnerRepo"
                    value={settings.githubOwnerRepo}
                    helpText={translate('UpdateSourceHelpText')}
                    onChange={handleInputChange}
                  />
                </FormGroup>

                {save.error ? (
                  <Alert kind={kinds.DANGER}>
                    {getErrorMessage(save.error)}
                  </Alert>
                ) : null}
              </div>
            ) : null}
          </>
        ) : null}
      </ModalBody>

      <ModalFooter>
        <div className={styles.footer}>
          <div className={styles.footerLinks}>
            <Link to="/system/updates" onPress={onModalClose}>
              {translate('UpdateHistory')}
            </Link>

            {status ? (
              <Link to={status.releasesUrl}>
                {translate('ReleasesOnGitHub')}{' '}
                <Icon name={icons.EXTERNAL_LINK} size={11} />
              </Link>
            ) : null}
          </div>

          <div>
            <SpinnerButton
              kind={kinds.PRIMARY}
              isSpinning={save.isPending}
              isDisabled={!hasChanges}
              onPress={handleSavePress}
            >
              {translate('Save')}
            </SpinnerButton>

            <Button onPress={onModalClose}>{translate('Close')}</Button>
          </div>
        </div>
      </ModalFooter>
    </ModalContent>
  );
}

export default InfoModalContent;
