import React, { useCallback, useEffect, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import IconButton from 'Components/Link/IconButton';
import Link from 'Components/Link/Link';
import useKeyboardShortcuts from 'Helpers/Hooks/useKeyboardShortcuts';
import { icons } from 'Helpers/Props';
import { setIsSidebarVisible } from 'Store/Actions/appActions';
import translate from 'Utilities/String/translate';
import InfoModal from './Info/InfoModal';
import { useUpdateStatus } from './Info/useUpdateStatus';
import KeyboardShortcutsModal from './KeyboardShortcutsModal';
import PageHeaderActionsMenu from './PageHeaderActionsMenu';
import SafeForWorkButtonConnector from './SafeForWorkButtonConnector';
import SeriesSearchInput from './SeriesSearchInput';
import styles from './PageHeader.css';

function PageHeader() {
  const dispatch = useDispatch();

  const { isSidebarVisible } = useSelector((state: AppState) => state.app);

  const [isKeyboardShortcutsModalOpen, setIsKeyboardShortcutsModalOpen] =
    useState(false);

  const [isInfoModalOpen, setIsInfoModalOpen] = useState(false);
  const { data: updateStatus } = useUpdateStatus();
  const hasUpdate = !!updateStatus?.updateAvailable;

  const { bindShortcut, unbindShortcut } = useKeyboardShortcuts();

  const handleInfoPress = useCallback(() => {
    setIsInfoModalOpen(true);
  }, []);

  const handleInfoModalClose = useCallback(() => {
    setIsInfoModalOpen(false);
  }, []);

  const handleSidebarToggle = useCallback(() => {
    dispatch(setIsSidebarVisible({ isSidebarVisible: !isSidebarVisible }));
  }, [isSidebarVisible, dispatch]);

  const handleOpenKeyboardShortcutsModal = useCallback(() => {
    setIsKeyboardShortcutsModalOpen(true);
  }, []);

  const handleKeyboardShortcutsModalClose = useCallback(() => {
    setIsKeyboardShortcutsModalOpen(false);
  }, []);

  useEffect(() => {
    bindShortcut(
      'openKeyboardShortcutsModal',
      handleOpenKeyboardShortcutsModal
    );

    return () => {
      unbindShortcut('openKeyboardShortcutsModal');
    };
  }, [handleOpenKeyboardShortcutsModal, bindShortcut, unbindShortcut]);

  return (
    <div className={styles.header}>
      <div className={styles.logoContainer}>
        <Link className={styles.logoLink} to="/">
          <img
            className={styles.logo}
            src={`${window.Whisparr.urlBase}/Content/Images/logo.svg`}
            alt="Whisparr Logo"
          />
          <span className={styles.wordmark}>Whisparr</span>
        </Link>
      </div>

      <div className={styles.sidebarToggleContainer}>
        <IconButton
          id="sidebar-toggle-button"
          name={icons.NAVBAR_COLLAPSE}
          aria-label={translate('Menu')}
          onPress={handleSidebarToggle}
        />
      </div>

      <SeriesSearchInput />

      <div className={styles.right}>
        <SafeForWorkButtonConnector />

        <div className={styles.info}>
          <IconButton
            name={icons.INFO}
            aria-label={translate('Info')}
            title={
              hasUpdate
                ? translate('UpdateAvailableVersion', {
                    version: updateStatus?.latestVersion ?? '',
                  })
                : translate('Info')
            }
            size={16}
            onPress={handleInfoPress}
          />
          {hasUpdate ? <span className={styles.updateDot} /> : null}
        </div>

        <IconButton
          className={styles.donate}
          name={icons.HEART}
          aria-label={translate('Donate')}
          to="https://whisparr.com/donate.html"
          size={14}
          title={translate('Donate')}
        />

        <PageHeaderActionsMenu
          onKeyboardShortcutsPress={handleOpenKeyboardShortcutsModal}
        />
      </div>

      <InfoModal isOpen={isInfoModalOpen} onModalClose={handleInfoModalClose} />

      <KeyboardShortcutsModal
        isOpen={isKeyboardShortcutsModalOpen}
        onModalClose={handleKeyboardShortcutsModalClose}
      />
    </div>
  );
}

export default PageHeader;
