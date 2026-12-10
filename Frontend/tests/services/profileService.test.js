import { beforeEach, describe, expect, it } from 'vitest';
import {
  followUser, getUserFollowers, getUserFollowing, getUserProfile, getUserSuggestions,
  getUserTweets, unfollowUser, updateMyProfile, uploadAvatar
} from '../../src/services/profileService.js';
import { lastRequest, login, mockFetch, mockNetworkError } from '../helpers.js';

const profile = { id: '1', username: 'ali_test', displayName: 'Ali Test', followerCount: 0 };

function imageFile(type = 'image/png', sizeInBytes = 1024) {
  return new File([new Uint8Array(sizeInBytes)], 'avatar', { type });
}

describe('profileService', () => {
  beforeEach(() => sessionStorage.clear());

  describe('getUserProfile', () => {
    it('kullanıcı adını kırpıp profil adresine gider', async () => {
      const fetchMock = mockFetch(200, profile);

      const result = await getUserProfile('  ali_test ');

      expect(result).toEqual(profile);
      expect(lastRequest(fetchMock).url).toBe('http://api.test/api/users/ali_test');
    });

    it('boş kullanıcı adında istek atmaz', async () => {
      const fetchMock = mockFetch(200, profile);

      await expect(getUserProfile('   ')).rejects.toThrow('Kullanıcı adı belirtilmedi.');
      expect(fetchMock).not.toHaveBeenCalled();
    });

    it('olmayan kullanıcıda (404) hata verir', async () => {
      mockFetch(404, { title: 'Not Found' });

      await expect(getUserProfile('olmayan')).rejects.toThrow('Not Found');
    });

    it('cevapta kullanıcı adı yoksa hata verir', async () => {
      mockFetch(200, { id: '1' });

      await expect(getUserProfile('ali_test')).rejects.toThrow('Profil verisi beklenen formatta değil.');
    });
  });

  it('getUserTweets cursor ile profil tweetlerini ister', async () => {
    const fetchMock = mockFetch(200, { items: [], nextCursor: null });

    await getUserTweets('ali_test', 'c1');

    expect(lastRequest(fetchMock).url).toBe('http://api.test/api/users/ali_test/tweets?cursor=c1');
  });

  describe('updateMyProfile', () => {
    it('giriş yapılmadıysa hata verir', async () => {
      await expect(updateMyProfile({ displayName: 'Ali' })).rejects.toThrow('giriş yapmalısınız');
    });

    it('boş alanları null olarak PUT eder', async () => {
      login('abc');
      const fetchMock = mockFetch(200, profile);

      await updateMyProfile({ displayName: 'Ali', bio: '', location: '', website: '', avatarUrl: '' });

      const { url, options } = lastRequest(fetchMock);
      expect(url).toBe('http://api.test/api/users/me');
      expect(options.method).toBe('PUT');
      expect(options.headers.Authorization).toBe('Bearer abc');
      expect(JSON.parse(options.body)).toEqual({
        displayName: 'Ali', bio: null, location: null, website: null, avatarUrl: null
      });
    });

    it('backend doğrulama hatalarını birleştirerek gösterir', async () => {
      login();
      mockFetch(400, { errors: { bio: ['Bio en fazla 160 karakter olabilir.'] } });

      await expect(updateMyProfile({ displayName: 'Ali', bio: 'x'.repeat(161) }))
        .rejects.toThrow('Bio en fazla 160 karakter olabilir.');
    });
  });

  describe('uploadAvatar', () => {
    it('giriş yapılmadıysa veya dosya seçilmediyse istek atmaz', async () => {
      const fetchMock = mockFetch(200, profile);

      await expect(uploadAvatar(imageFile())).rejects.toThrow('giriş yapmalısınız');
      login();
      await expect(uploadAvatar(null)).rejects.toThrow('Lütfen bir fotoğraf seçin.');
      expect(fetchMock).not.toHaveBeenCalled();
    });

    it('JPEG, PNG ve WebP dışındaki dosyaları reddeder', async () => {
      login();
      const fetchMock = mockFetch(200, profile);

      await expect(uploadAvatar(imageFile('image/gif'))).rejects.toThrow('Yalnızca JPEG, PNG ve WebP');
      await expect(uploadAvatar(imageFile('application/pdf'))).rejects.toThrow('Yalnızca JPEG, PNG ve WebP');
      expect(fetchMock).not.toHaveBeenCalled();
    });

    it('4 MB\'tan büyük dosyayı reddeder, tam 4 MB\'ı kabul eder', async () => {
      login();
      const fetchMock = mockFetch(200, profile);

      await expect(uploadAvatar(imageFile('image/png', 4 * 1024 * 1024 + 1)))
        .rejects.toThrow('4 MB sınırını aşamaz');
      await expect(uploadAvatar(imageFile('image/png', 4 * 1024 * 1024))).resolves.toEqual(profile);
      expect(fetchMock).toHaveBeenCalledTimes(1);
    });

    it('dosyayı "file" alanıyla form verisi olarak gönderir', async () => {
      login('abc');
      const fetchMock = mockFetch(200, profile);
      const file = imageFile('image/webp');

      await uploadAvatar(file);

      const { url, options } = lastRequest(fetchMock);
      expect(url).toBe('http://api.test/api/users/me/avatar');
      expect(options.method).toBe('POST');
      expect(options.body).toBeInstanceOf(FormData);
      expect(options.body.get('file')).toBeInstanceOf(File);
      // Content-Type elle verilmemeli; tarayıcı multipart sınırını kendisi ekler.
      expect(options.headers['Content-Type']).toBeUndefined();
    });
  });

  describe('takip işlemleri', () => {
    it('followUser POST, unfollowUser DELETE kullanır ve @ işaretini temizler', async () => {
      login('abc');
      const fetchMock = mockFetch(204, undefined);

      await followUser('@veli_test');
      const follow = lastRequest(fetchMock);
      await unfollowUser(' veli_test ');
      const unfollow = lastRequest(fetchMock);

      expect(follow.url).toBe('http://api.test/api/users/veli_test/follow');
      expect(follow.options.method).toBe('POST');
      expect(follow.options.headers.Authorization).toBe('Bearer abc');
      expect(unfollow.url).toBe('http://api.test/api/users/veli_test/follow');
      expect(unfollow.options.method).toBe('DELETE');
    });

    it('kendini takip etmeye çalışınca (400) backend mesajını gösterir', async () => {
      login();
      mockFetch(400, { title: 'One or more validation errors occurred.' });

      await expect(followUser('ali_test')).rejects.toThrow('One or more validation errors occurred.');
    });

    it('giriş yapılmadıysa takip isteği atmaz', async () => {
      const fetchMock = mockFetch(204, undefined);

      await expect(followUser('veli_test')).rejects.toThrow('giriş yapmalısınız');
      expect(fetchMock).not.toHaveBeenCalled();
    });

    it('takipçi ve takip edilen listelerini getirir', async () => {
      const fetchMock = mockFetch(200, [{ username: 'veli_test' }]);

      const followers = await getUserFollowers('ali_test');
      expect(lastRequest(fetchMock).url).toBe('http://api.test/api/users/ali_test/followers');
      const following = await getUserFollowing('ali_test');
      expect(lastRequest(fetchMock).url).toBe('http://api.test/api/users/ali_test/following');

      expect(followers).toHaveLength(1);
      expect(following).toHaveLength(1);
    });

    it('liste yerine başka bir şey gelirse hata verir', async () => {
      mockFetch(200, { items: [] });

      await expect(getUserFollowers('ali_test')).rejects.toThrow('Takipçi verisi beklenen formatta değil.');
    });

    it('sunucuya ulaşılamazsa anlaşılır hata verir', async () => {
      mockNetworkError();

      await expect(getUserFollowing('ali_test')).rejects.toThrow('Takip edilen listesine ulaşılamadı.');
    });
  });

  describe('getUserSuggestions', () => {
    it('giriş yapılmadıysa hata verir', async () => {
      await expect(getUserSuggestions()).rejects.toThrow('giriş yapmalısınız');
    });

    it('token ile öneri listesini getirir', async () => {
      login('abc');
      const fetchMock = mockFetch(200, [{ username: 'ayse_test' }]);

      const suggestions = await getUserSuggestions();

      expect(suggestions).toEqual([{ username: 'ayse_test' }]);
      expect(lastRequest(fetchMock).url).toBe('http://api.test/api/users/suggestions');
      expect(lastRequest(fetchMock).options.headers.Authorization).toBe('Bearer abc');
    });
  });
});
