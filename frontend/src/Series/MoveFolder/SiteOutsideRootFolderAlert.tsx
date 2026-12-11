import React, { useEffect } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import Alert from 'Components/Alert';
import Button from 'Components/Link/Button';
import { kinds, sizes } from 'Helpers/Props';
import { fetchRootFolders } from 'Store/Actions/rootFolderActions';
import createRootFoldersSelector from 'Store/Selectors/createRootFoldersSelector';
import translate from 'Utilities/String/translate';
import styles from './SiteOutsideRootFolderAlert.css';

interface SiteOutsideRootFolderAlertProps {
  path: string;
  onMovePress: () => void;
}

function isInside(root: string, path: string) {
  const normalize = (p: string) => p.replace(/[\\/]+$/, '').toLowerCase();
  const r = normalize(root);
  const p = normalize(path);

  return p.startsWith(`${r}/`) || p.startsWith(`${r}\\`);
}

function SiteOutsideRootFolderAlert({
  path,
  onMovePress,
}: SiteOutsideRootFolderAlertProps) {
  const dispatch = useDispatch();
  const { isPopulated, isFetching, items } = useSelector(
    createRootFoldersSelector()
  );

  useEffect(() => {
    if (!isPopulated && !isFetching) {
      dispatch(fetchRootFolders());
    }
  }, [isPopulated, isFetching, dispatch]);

  if (
    !isPopulated ||
    !items.length ||
    items.some((r) => isInside(r.path, path))
  ) {
    return null;
  }

  return (
    <Alert kind={kinds.WARNING}>
      <div className={styles.content}>
        <span>{translate('SiteOutsideRootFolderAlert')}</span>
        <Button size={sizes.SMALL} kind={kinds.WARNING} onPress={onMovePress}>
          {translate('MoveSiteFolder')}
        </Button>
      </div>
    </Alert>
  );
}

export default SiteOutsideRootFolderAlert;
