import React from 'react';
import Modal from 'Components/Modal/Modal';
import Movie from 'Movies/Movie';
import MovieDetailsModalContent from './MovieDetailsModalContent';

interface MovieDetailsModalProps {
  movie?: Movie;
  isSavingMonitored: boolean;
  monitorError: string | null;
  onToggleMonitored: (id: number, monitored: boolean) => void;
  onGenrePress: (genre: string) => void;
  onModalClose: () => void;
}

function MovieDetailsModal({
  movie,
  onModalClose,
  ...otherProps
}: MovieDetailsModalProps) {
  return (
    <Modal isOpen={!!movie} onModalClose={onModalClose}>
      {movie ? (
        <MovieDetailsModalContent
          key={movie.id}
          movie={movie}
          onModalClose={onModalClose}
          {...otherProps}
        />
      ) : null}
    </Modal>
  );
}

export default MovieDetailsModal;
