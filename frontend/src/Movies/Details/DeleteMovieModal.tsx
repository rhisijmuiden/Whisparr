import React, { useCallback, useEffect, useState } from 'react';
import requestApi from 'AutoImport/requestApi';
import Alert from 'Components/Alert';
import CheckInput from 'Components/Form/CheckInput';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { kinds, sizes } from 'Helpers/Props';
import Movie from 'Movies/Movie';
import { MOVIES_PATH } from 'Movies/useMovies';
import { CheckInputChanged } from 'typings/inputs';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import styles from './DeleteMovieModal.css';

interface DeleteMovieModalProps {
  isOpen: boolean;
  movie: Movie;
  onDeleted: () => void;
  onModalClose: () => void;
}

function DeleteMovieModal({
  isOpen,
  movie,
  onDeleted,
  onModalClose,
}: DeleteMovieModalProps) {
  const { id, title, hasFile, path, sizeOnDisk } = movie;
  const [deleteFiles, setDeleteFiles] = useState(false);
  const [isDeleting, setIsDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Deleting a file is a choice to make every time
  useEffect(() => {
    if (isOpen) {
      setDeleteFiles(false);
      setError(null);
    }
  }, [isOpen]);

  const handleDeleteFilesChange = useCallback(
    ({ value }: CheckInputChanged) => {
      setDeleteFiles(value);
    },
    []
  );

  const handleDeletePress = useCallback(async () => {
    setIsDeleting(true);
    setError(null);

    try {
      await requestApi(`${MOVIES_PATH}/${id}?deleteFiles=${deleteFiles}`, {
        method: 'DELETE',
      });
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setIsDeleting(false);
      return;
    }

    onDeleted();
  }, [id, deleteFiles, onDeleted]);

  return (
    <Modal isOpen={isOpen} size={sizes.SMALL} onModalClose={onModalClose}>
      <ModalContent onModalClose={onModalClose}>
        <ModalHeader>{translate('DeleteMovieHeader', { title })}</ModalHeader>

        <ModalBody>
          <p className={styles.message}>{translate('DeleteMovieMessage')}</p>

          {hasFile ? (
            <div className={styles.fileOption}>
              <CheckInput
                containerClassName={styles.check}
                name="deleteFiles"
                value={deleteFiles}
                kind={kinds.DANGER}
                helpText={translate('DeleteMovieFile', {
                  size: formatBytes(sizeOnDisk ?? 0),
                })}
                onChange={handleDeleteFilesChange}
              />
              {path ? <div className={styles.path}>{path}</div> : null}
            </div>
          ) : null}

          {error ? <Alert kind={kinds.DANGER}>{error}</Alert> : null}
        </ModalBody>

        <ModalFooter>
          <Button onPress={onModalClose}>{translate('Cancel')}</Button>

          <SpinnerButton
            kind={kinds.DANGER}
            isSpinning={isDeleting}
            onPress={handleDeletePress}
          >
            {translate(deleteFiles ? 'DeleteMovieAndFile' : 'DeleteMovie')}
          </SpinnerButton>
        </ModalFooter>
      </ModalContent>
    </Modal>
  );
}

export default DeleteMovieModal;
